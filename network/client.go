package lan

import (
	"context"
	"encoding/binary"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/url"
	"sort"
	"strings"
	"sync/atomic"
	"time"

	"github.com/coder/websocket"
	"github.com/coder/websocket/wsjson"
	"github.com/pion/ice/v4"
	"github.com/pion/webrtc/v4"
	"golang.org/x/time/rate"
)

type Settings struct {
	Home                                                    bool
	BackupTunnel                                            bool
	Server, Name, Invite, Password, HostKey, Build, Faction string
	Create, RelayOnly, ShortInvite                          bool
	ExtraPort                                               int
}
type Player struct {
	Member
	IP, Path           string
	Ping, Jitter, Loss int
}
type Status struct {
	State, Detail, Invite, IP string
	Slot                      int
	Locked                    bool
	Players                   []Player
	Sent, Received, Dropped   uint64
}
type Adapter interface {
	io.ReadWriteCloser
	MAC() net.HardwareAddr
	Configure(context.Context, int) error
}
type preflightAdapter interface {
	Preflight(context.Context) error
}
type Client struct {
	Publish   Publisher
	route     homeRoute
	outerHTTP *http.Client
	Settings
	Adapter Adapter
	Report  func(Status)
	Kick    <-chan int
	// Explicitly enabled only by integration tests inside this package.
	loopback         bool
	configureNetwork func(*webrtc.SettingEngine)
}
type sigSession struct {
	c       *websocket.Conn
	ctx     context.Context
	cancel  context.CancelFunc
	sigTx   chan Signal
	probeTx chan []byte
	relayTx chan []byte
}
type sigUpEvent struct {
	ss      *sigSession
	welcome Signal
}
type sigDownEvent struct {
	ss  *sigSession
	err error
}
type dupItem struct {
	slot int
	peer *link
	due  time.Time
	pkt  []byte
}
type event struct {
	source  int
	relayed bool
	sig     *sigSession
	sigUp   *sigUpEvent
	sigDown *sigDownEvent
	dup     *dupItem
	peer    *link
	pc      *webrtc.PeerConnection
	data    []byte
	desc    *Signal
	err     error
	fatal   error
}
type link struct {
	viaHost       bool
	flows         flows
	who           Member
	pc            *webrtc.PeerConnection
	dc            *webrtc.DataChannel
	epoch         string
	since         time.Time
	lastAck       time.Time
	lastDirectRx  time.Time
	directUpSince time.Time
	preferRelay   bool
	directProbeOK int
	nextRetry     time.Time
	backoff       time.Duration
	ping, jitter  int
	samples       [30]int
	id            int
	txSeq         uint32
	rxSeqInit     bool
	rxSeqMax      uint32
	rxSeqBits     uint64
	limit         *rate.Limiter
}
type mesh struct {
	*Client
	ctx          context.Context
	meshCtx      context.Context
	curSig       *sigSession
	key          string
	me           Member
	status       Status
	config       webrtc.Configuration
	peers        map[int]*link
	events       chan event
	dupCh        chan dupItem
	tunnelClosed <-chan struct{}
	tunnelDown   bool
	hubRelay     bool
	directActive atomic.Bool
}

func (m *mesh) canRelay() bool { return m.Home || m.hubRelay }

func samePeerInstance(a, b Member) bool {
	if a.Slot != b.Slot || a.MAC != b.MAC || a.Name != b.Name {
		return false
	}
	if a.Instance != "" || b.Instance != "" {
		return a.Instance == b.Instance
	}
	return a.Session == b.Session
}
func shouldRedundant(eth []byte, loss int) bool {
	if len(eth) < 14 {
		return false
	}
	// Always protect ARP so virtual LAN resolution never stalls on lossy lines.
	if eth[12] == 0x08 && eth[13] == 0x06 {
		return true
	}
	if loss < 3 {
		return false
	}
	// Protect LAN broadcasts (Zero Hour lobby discovery) at >= 3% loss,
	// and small game frames (<= 512 bytes) at >= 5% loss.
	if eth[0] == 0xff && eth[1] == 0xff && eth[2] == 0xff && eth[3] == 0xff && eth[4] == 0xff && eth[5] == 0xff {
		return true
	}
	return loss >= 5 && len(eth) <= 512
}
func (p *link) acceptSeq(seq uint32) bool {
	if !p.rxSeqInit {
		p.rxSeqInit = true
		p.rxSeqMax = seq
		p.rxSeqBits = 1
		return true
	}
	diff := int32(seq - p.rxSeqMax)
	if diff == 0 {
		return false
	}
	if diff > 0 {
		shift := uint32(diff)
		if shift >= 64 {
			p.rxSeqBits = 1
		} else {
			p.rxSeqBits = (p.rxSeqBits << shift) | 1
		}
		p.rxSeqMax = seq
		return true
	}
	age := uint32(-diff)
	if age >= 64 {
		return false
	}
	mask := uint64(1) << age
	if p.rxSeqBits&mask != 0 {
		return false
	}
	p.rxSeqBits |= mask
	return true
}
func (m *mesh) lifeCtx() context.Context {
	if m.meshCtx != nil {
		return m.meshCtx
	}
	return m.ctx
}
func (m *mesh) post(e event) {
	select {
	case m.events <- e:
	case <-m.lifeCtx().Done():
	}
}
func (m *mesh) enqueueSignal(s Signal) error {
	ss := m.curSig
	if ss == nil {
		return errors.New("signaling reconnecting")
	}
	select {
	case ss.sigTx <- s:
		return nil
	case <-ss.ctx.Done():
		return ss.ctx.Err()
	case <-m.lifeCtx().Done():
		return m.lifeCtx().Err()
	default:
		return errors.New("signaling send queue full")
	}
}
func (m *mesh) applyICE(s Signal) error {
	cfg := webrtc.Configuration{}
	if len(s.STUN) > 0 {
		cfg.ICEServers = append(cfg.ICEServers, webrtc.ICEServer{URLs: s.STUN})
	}
	if len(s.TURN) > 0 {
		cfg.ICEServers = append(cfg.ICEServers, webrtc.ICEServer{URLs: s.TURN, Username: s.Username, Credential: s.Credential})
	}
	if m.RelayOnly && !m.canRelay() && !s.Relay {
		if len(s.TURN) == 0 {
			return reject("Relay only requires TURN on this server")
		}
		cfg.ICETransportPolicy = webrtc.ICETransportPolicyRelay
	}
	m.config = cfg
	return nil
}
func (m *mesh) channel(p *link, pc *webrtc.PeerConnection, dc *webrtc.DataChannel) {
	dc.OnMessage(func(msg webrtc.DataChannelMessage) {
		if len(msg.Data) > 1520 || !p.limit.Allow() {
			return
		}
		m.post(event{peer: p, pc: pc, data: msg.Data})
	})
}
func (m *mesh) connect(w Member, offer *Signal) error {
	se := webrtc.SettingEngine{}
	se.SetICEMulticastDNSMode(ice.MulticastDNSModeDisabled)
	se.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4, webrtc.NetworkTypeUDP6})
	se.SetIncludeLoopbackCandidate(m.loopback)
	if m.configureNetwork != nil {
		m.configureNetwork(&se)
	}
	se.SetInterfaceFilter(func(name string) bool {
		low := strings.ToLower(name)
		for _, skip := range []string{"genlink", "warfynx", "vethernet", "wsl", "vmware", "virtualbox", "radmin", "hamachi", "zerotier", "tailscale", "minilan"} {
			if strings.Contains(low, skip) {
				return false
			}
		}
		return true
	})
	filter := func(ip net.IP) bool {
		return (ip.IsGlobalUnicast() || m.loopback && ip.IsLoopback()) && !(ip.To4() != nil && ip.To4()[0] == 10 && ip.To4()[1] == 214 && ip.To4()[2] == 73)
	}
	se.SetIPFilter(filter)
	se.SetRemoteIPFilter(filter)
	se.SetICETimeouts(10*time.Second, 25*time.Second, 1500*time.Millisecond)
	pc, err := webrtc.NewAPI(webrtc.WithSettingEngine(se)).NewPeerConnection(m.config)
	if err != nil {
		return err
	}
	p := m.peers[w.Slot]
	if p == nil || !samePeerInstance(p.who, w) {
		if p != nil && p.pc != nil {
			go p.pc.Close()
		}
		p = &link{who: w, ping: -1, jitter: -1, limit: rate.NewLimiter(1200, 360), viaHost: m.canRelay(), flows: make(flows)}
		m.peers[w.Slot] = p
	} else {
		p.who = w
		if p.pc != nil {
			go p.pc.Close()
		}
	}
	p.pc = pc
	p.dc = nil
	p.directUpSince = time.Time{}
	p.lastDirectRx = time.Time{}
	p.preferRelay = false
	p.directProbeOK = 0
	p.since = time.Now()
	p.epoch = randomKey()
	if offer != nil {
		p.epoch = offer.Epoch
	}
	minNext := time.Now().Add(5 * time.Second)
	if p.nextRetry.Before(minNext) {
		p.nextRetry = minNext
	}
	ordered := false
	retransmits := uint16(0)
	negotiated := true
	id := uint16(0)
	dc, err := pc.CreateDataChannel("ethernet", &webrtc.DataChannelInit{Negotiated: &negotiated, ID: &id, Ordered: &ordered, MaxRetransmits: &retransmits})
	if err != nil {
		go pc.Close()
		p.pc = nil
		p.dc = nil
		return err
	}
	p.dc = dc
	m.channel(p, pc, dc)
	hasTURN := false
	for _, srv := range m.config.ICEServers {
		if srv.Username != "" {
			hasTURN = true
			break
		}
	}
	gotPublic := make(chan struct{}, 1)
	pc.OnICECandidate(func(cand *webrtc.ICECandidate) {
		if cand == nil {
			return
		}
		if hasTURN {
			if cand.Typ == webrtc.ICECandidateTypeRelay {
				select {
				case gotPublic <- struct{}{}:
				default:
				}
			}
			return
		}
		if cand.Typ == webrtc.ICECandidateTypeSrflx || cand.Typ == webrtc.ICECandidateTypeRelay {
			select {
			case gotPublic <- struct{}{}:
			default:
			}
		}
	})
	epoch := p.epoch
	life := m.lifeCtx()
	go func() {
		var desc webrtc.SessionDescription
		var err error
		if offer != nil {
			err = pc.SetRemoteDescription(webrtc.SessionDescription{Type: webrtc.SDPTypeOffer, SDP: offer.SDP})
			if err == nil {
				desc, err = pc.CreateAnswer(nil)
			}
		} else {
			desc, err = pc.CreateOffer(nil)
		}
		done := webrtc.GatheringCompletePromise(pc)
		if err == nil {
			err = pc.SetLocalDescription(desc)
		}
		if err != nil {
			m.post(event{peer: p, pc: pc, err: err})
			return
		}
		maxDur := 4500 * time.Millisecond
		if hasTURN {
			maxDur = 5500 * time.Millisecond
		}
		maxWait := time.NewTimer(maxDur)
		defer maxWait.Stop()
		var grace <-chan time.Time
		var graceTimer *time.Timer
	gathering:
		for {
			select {
			case <-life.Done():
				if graceTimer != nil {
					graceTimer.Stop()
				}
				return
			case <-done:
				break gathering
			case <-maxWait.C:
				break gathering
			case <-gotPublic:
				if graceTimer == nil {
					// Once a public candidate arrives, give other STUN/TURN servers 1.2s,
					// then proceed immediately instead of waiting on blocked STUN servers.
					graceTimer = time.NewTimer(1200 * time.Millisecond)
					grace = graceTimer.C
				}
			case <-grace:
				break gathering
			}
		}
		if graceTimer != nil {
			graceTimer.Stop()
		}
		local := pc.LocalDescription()
		if local == nil {
			return
		}
		s := Signal{Kind: "sdp", To: w.Slot, Epoch: epoch, SDP: local.SDP}
		m.post(event{peer: p, pc: pc, desc: &s})
	}()
	return nil
}
func (m *mesh) handle(s Signal) error {
	switch s.Kind {
	case "error":
		return reject(s.Error)
	case "roster":
		m.status.Locked = s.Locked
		present := map[int]Member{}
		for _, w := range s.Roster {
			if w.Slot < 1 || w.Slot > 8 || len(w.Address()) != 6 {
				return reject("Invalid roster")
			}
			present[w.Slot] = w
		}
		for i, p := range m.peers {
			w, ok := present[i]
			if !ok {
				delete(m.peers, i)
				if p.pc != nil {
					go p.pc.Close()
				}
				continue
			}
			if samePeerInstance(p.who, w) {
				// Keep healthy Direct or Host relay peer intact when peer only refreshed signaling Session.
				if p.who == w || p.ready() || (m.canRelay() && time.Since(p.lastAck) < 6*time.Second) {
					p.who = w
					continue
				}
			}
			delete(m.peers, i)
			if p.pc != nil {
				go p.pc.Close()
			}
		}
		for i, w := range present {
			if i == m.me.Slot || m.peers[i] != nil {
				continue
			}
			if i > m.me.Slot && !(m.canRelay() && m.RelayOnly) {
				if err := m.connect(w, nil); err != nil {
					return err
				}
			} else {
				m.peers[i] = &link{who: w, ping: -1, jitter: -1, viaHost: m.canRelay(), flows: make(flows), limit: rate.NewLimiter(1200, 360)}
			}
		}
		m.report()
	case "sdp":
		if m.canRelay() && m.RelayOnly {
			return nil
		}
		p := m.peers[s.From]
		if p == nil || !equal(s.Signature, signed(m.key, s, p.who, m.me)) {
			return nil
		}
		if s.From < m.me.Slot {
			return m.connect(p.who, &s)
		}
		if p.pc != nil && s.Epoch == p.epoch && p.pc.RemoteDescription() == nil {
			if err := p.pc.SetRemoteDescription(webrtc.SessionDescription{Type: webrtc.SDPTypeAnswer, SDP: s.SDP}); err != nil {
				m.status.Detail = err.Error()
			}
			return nil
		}
	}
	return nil
}
func (p *link) ready() bool {
	return p.dc != nil && p.dc.ReadyState() == webrtc.DataChannelStateOpen && p.pc != nil && p.pc.ConnectionState() == webrtc.PeerConnectionStateConnected
}
func (p *link) useDirect(now time.Time, home bool) bool {
	if !p.ready() {
		p.directUpSince = time.Time{}
		return false
	}
	if p.directUpSince.IsZero() {
		p.directUpSince = now
	}
	if !home {
		return true
	}
	if p.preferRelay {
		return false
	}
	if !p.lastDirectRx.IsZero() {
		if now.Sub(p.lastDirectRx) > 2500*time.Millisecond {
			p.preferRelay = true
			p.directProbeOK = 0
			return false
		}
		return true
	}
	if now.Sub(p.directUpSince) > 3*time.Second {
		p.preferRelay = true
		p.directProbeOK = 0
		return false
	}
	return true
}
func (p *link) path(home bool) string {
	if p.ready() && !p.preferRelay {
		pair, e := p.pc.SCTP().Transport().ICETransport().GetSelectedCandidatePair()
		if e == nil && pair != nil {
			if pair.Local.Typ == webrtc.ICECandidateTypeRelay || pair.Remote.Typ == webrtc.ICECandidateTypeRelay {
				return "Relay"
			}
			return "Direct"
		}
	}
	if p.viaHost && time.Since(p.lastAck) < 6*time.Second {
		if home {
			return "Host relay"
		}
		return "Relay"
	}
	return "Connecting"
}
func (m *mesh) transmit(p *link, b []byte, relay bool) error {
	if relay {
		ss := m.curSig
		if ss == nil {
			return errors.New("signaling reconnecting")
		}
		pkt := make([]byte, 1+len(b))
		pkt[0] = byte(p.who.Slot)
		copy(pkt[1:], b)
		if len(b) == 13 && (b[0] == 1 || b[0] == 2) {
			select {
			case ss.probeTx <- pkt:
				return nil
			default:
				select {
				case <-ss.probeTx:
				default:
				}
				select {
				case ss.probeTx <- pkt:
					return nil
				default:
					return errors.New("relay probe busy")
				}
			}
		}
		select {
		case ss.relayTx <- pkt:
			return nil
		default:
			// Drop-oldest when congested so game traffic delivers newest state instead of lagging.
			select {
			case <-ss.relayTx:
				m.status.Dropped++
			default:
			}
			select {
			case ss.relayTx <- pkt:
				return nil
			default:
				return errors.New("relay busy")
			}
		}
	}
	if p.dc == nil || p.dc.ReadyState() != webrtc.DataChannelStateOpen || p.dc.BufferedAmount() >= 65536 {
		return errors.New("busy")
	}
	return p.dc.Send(b)
}
func (m *mesh) probe(p *link, relay bool) {
	p.id++
	b := make([]byte, 13)
	b[0] = 1
	binary.BigEndian.PutUint32(b[1:], uint32(p.id))
	binary.BigEndian.PutUint64(b[5:], uint64(time.Now().UnixNano()))
	p.samples[p.id%30] = -1
	_ = m.transmit(p, b, relay)
}
func (m *mesh) shadowDirectProbe(p *link) {
	b := make([]byte, 13)
	b[0] = 1
	// id == 0 tells receiver to echo without polluting active relay loss stats.
	binary.BigEndian.PutUint64(b[5:], uint64(time.Now().UnixNano()))
	_ = m.transmit(p, b, false)
}
func (p *link) ack(b []byte) {
	id := int(binary.BigEndian.Uint32(b[1:]))
	rtt := int(time.Since(time.Unix(0, int64(binary.BigEndian.Uint64(b[5:])))).Round(time.Millisecond) / time.Millisecond)
	if id <= 0 || id > p.id || id <= p.id-30 || p.samples[id%30] != -1 || rtt < 0 || rtt > 10000 {
		return
	}
	p.samples[id%30] = 1
	if p.ping >= 0 {
		diff := rtt - p.ping
		if diff < 0 {
			diff = -diff
		}
		if p.jitter < 0 {
			p.jitter = diff
		} else {
			p.jitter = (3*p.jitter + diff + 2) / 4
		}
	}
	p.ping = rtt
	p.lastAck = time.Now()
}
func (p *link) loss() int {
	lost, total := 0, 0
	for i := max(1, p.id-29); i <= p.id-2; i++ {
		total++
		if p.samples[i%30] < 0 {
			lost++
		}
	}
	if total == 0 {
		return -1
	}
	return lost * 100 / total
}
func (m *mesh) hasDirectPeer(now time.Time) bool {
	for _, p := range m.peers {
		if p.ready() && !p.preferRelay && (p.lastDirectRx.IsZero() || now.Sub(p.lastDirectRx) < 10*time.Second) {
			return true
		}
	}
	return false
}
func (m *mesh) report() {
	v := m.status
	v.Players = []Player{{m.me, v.IP, "Local", -1, -1, -1}}
	for _, p := range m.peers {
		ping, jitter := p.ping, p.jitter
		if time.Since(p.lastAck) > 6*time.Second {
			ping = -1
			jitter = -1
		}
		v.Players = append(v.Players, Player{p.who, IP(p.who.Slot).String(), p.path(m.Home), ping, jitter, p.loss()})
	}
	sort.Slice(v.Players, func(i, j int) bool { return v.Players[i].Slot < v.Players[j].Slot })
	m.Report(v)
}
func (m *mesh) process(e event) error {
	if e.fatal != nil {
		return e.fatal
	}
	if e.sigUp != nil {
		m.curSig = e.sigUp.ss
		m.me = e.sigUp.welcome.User
		if e.sigUp.welcome.Relay {
			m.hubRelay = true
		}
		if err := m.applyICE(e.sigUp.welcome); err != nil {
			return err
		}
		m.status.State = "Online"
		if !m.tunnelDown {
			m.status.Detail = ""
			if !m.canRelay() && len(e.sigUp.welcome.TURN) == 0 {
				m.status.Detail = "Server has no TURN fallback"
			}
		}
		m.report()
		return nil
	}
	if e.sigDown != nil {
		if m.curSig == e.sigDown.ss {
			m.curSig = nil
			direct := m.hasDirectPeer(time.Now())
			m.directActive.Store(direct)
			if direct {
				m.status.State = "Online"
				m.status.Detail = "Signaling interrupted — Direct peers stay online"
			} else {
				m.status.State = "Reconnecting"
				if e.sigDown.err != nil {
					m.status.Detail = e.sigDown.err.Error()
				}
			}
			m.report()
		}
		return nil
	}
	if e.dup != nil {
		p := m.peers[e.dup.slot]
		if p == e.dup.peer && p.useDirect(time.Now(), m.Home) {
			_ = m.transmit(p, e.dup.pkt, false)
		}
		return nil
	}
	if e.sig != nil && e.sig != m.curSig {
		// Ignore stale events from a previously replaced signaling socket.
		return nil
	}
	if e.relayed {
		e.peer = m.peers[e.source]
		if e.peer == nil || !m.canRelay() || !e.peer.limit.Allow() {
			return nil
		}
	}
	if e.peer == nil {
		if e.err != nil {
			return e.err
		}
		if e.desc != nil {
			return m.handle(*e.desc)
		}
		now := time.Now()
		var plain []byte
		for _, p := range m.peers {
			direct := p.useDirect(now, m.canRelay())
			if (direct || m.canRelay()) && check(e.data, m.me, p.who, m.ExtraPort, p.flows, true) {
				if direct && shouldRedundant(e.data, p.loss()) {
					p.txSeq++
					pkt := make([]byte, 5+len(e.data))
					pkt[0] = 3
					binary.BigEndian.PutUint32(pkt[1:5], p.txSeq)
					copy(pkt[5:], e.data)
					if m.transmit(p, pkt, false) == nil {
						m.status.Sent++
						if m.dupCh != nil {
							select {
							case m.dupCh <- dupItem{slot: p.who.Slot, peer: p, due: now.Add(12 * time.Millisecond), pkt: pkt}:
							default:
							}
						}
					} else {
						m.status.Dropped++
					}
					continue
				}
				if plain == nil {
					plain = append([]byte{0}, e.data...)
				}
				if m.transmit(p, plain, !direct) == nil {
					m.status.Sent++
				} else {
					m.status.Dropped++
				}
			}
		}
		return nil
	}
	p := e.peer
	if m.peers[p.who.Slot] != p {
		return nil
	}
	if e.pc != nil && p.pc != e.pc {
		return nil
	}
	if e.err != nil {
		m.status.Detail = e.err.Error()
		return nil
	}
	if e.desc != nil {
		s := *e.desc
		s.Signature = signed(m.key, s, m.me, p.who)
		_ = m.enqueueSignal(s)
		return nil
	}
	if len(e.data) == 0 || (p.dc == nil && !e.relayed) {
		return nil
	}
	if !e.relayed {
		p.lastDirectRx = time.Now()
	}
	b := e.data
	switch {
	case b[0] == 1 && len(b) == 13:
		reply := append([]byte(nil), b...)
		reply[0] = 2
		useRelay := e.relayed
		if !useRelay && binary.BigEndian.Uint32(b[1:]) != 0 {
			useRelay = !p.useDirect(time.Now(), m.canRelay())
		}
		_ = m.transmit(p, reply, useRelay)
	case b[0] == 2 && len(b) == 13:
		if !e.relayed && p.preferRelay {
			p.directProbeOK++
			if p.directProbeOK >= 2 {
				p.preferRelay = false
				p.directProbeOK = 0
			}
		}
		if binary.BigEndian.Uint32(b[1:]) != 0 {
			p.ack(b)
			if m.canRelay() && m.status.Detail != "" && m.curSig != nil && !m.tunnelDown {
				m.status.Detail = ""
			}
		}
	case b[0] == 0 && check(b[1:], p.who, m.me, m.ExtraPort, p.flows, false):
		if _, err := m.Adapter.Write(b[1:]); err != nil {
			return reject("TAP write: " + err.Error())
		}
		m.status.Received++
	case b[0] == 3 && len(b) >= 47:
		seq := binary.BigEndian.Uint32(b[1:5])
		if !p.acceptSeq(seq) {
			return nil
		}
		if check(b[5:], p.who, m.me, m.ExtraPort, p.flows, false) {
			if _, err := m.Adapter.Write(b[5:]); err != nil {
				return reject("TAP write: " + err.Error())
			}
			m.status.Received++
		} else {
			m.status.Dropped++
		}
	default:
		m.status.Dropped++
	}
	return nil
}
func (m *mesh) runSigSession(ss *sigSession) (bool, error) {
	stopWatch := context.AfterFunc(m.meshCtx, func() {
		ss.cancel()
		ss.c.CloseNow()
	})
	defer stopWatch()
	defer func() {
		ss.cancel()
		ss.c.CloseNow()
	}()
	go func() {
		for {
			// Prioritize signaling and latency probes ahead of bulk relayed game frames.
			select {
			case <-ss.ctx.Done():
				return
			case <-m.ctx.Done():
				return
			case s := <-ss.sigTx:
				if send(ss.ctx, ss.c, s) != nil {
					ss.cancel()
					ss.c.CloseNow()
					return
				}
				continue
			case pkt := <-ss.probeTx:
				if writePacket(ss.ctx, ss.c, pkt) != nil {
					ss.cancel()
					ss.c.CloseNow()
					return
				}
				continue
			default:
			}
			select {
			case <-ss.ctx.Done():
				return
			case <-m.ctx.Done():
				return
			case s := <-ss.sigTx:
				if send(ss.ctx, ss.c, s) != nil {
					ss.cancel()
					ss.c.CloseNow()
					return
				}
			case pkt := <-ss.probeTx:
				if writePacket(ss.ctx, ss.c, pkt) != nil {
					ss.cancel()
					ss.c.CloseNow()
					return
				}
			case pkt := <-ss.relayTx:
				if writePacket(ss.ctx, ss.c, pkt) != nil {
					ss.cancel()
					ss.c.CloseNow()
					return
				}
			}
		}
	}()
	go func() {
		t := time.NewTicker(15 * time.Second)
		defer t.Stop()
		for {
			select {
			case <-ss.ctx.Done():
				return
			case <-m.ctx.Done():
				return
			case <-t.C:
				wait, end := context.WithTimeout(ss.ctx, 15*time.Second)
				err := ss.c.Ping(wait)
				end()
				if err != nil {
					ss.cancel()
					ss.c.CloseNow()
					return
				}
			}
		}
	}()
	for {
		var s Signal
		kind, data, err := ss.c.Read(ss.ctx)
		if err == nil && kind == websocket.MessageBinary && m.canRelay() && len(data) > 1 && len(data) <= 1521 {
			m.post(event{sig: ss, source: int(data[0]), relayed: true, data: data[1:]})
			continue
		}
		if err == nil {
			err = json.Unmarshal(data, &s)
		}
		if err != nil {
			return false, err
		}
		m.post(event{sig: ss, desc: &s})
		if s.Kind == "error" {
			return true, reject(s.Error)
		}
	}
}
func (m *mesh) manageSignaling(initial *sigSession, hello Signal) {
	ss := initial
	lastOnline := time.Now()
	backoffSteps := []time.Duration{
		time.Second,
		2 * time.Second,
		3 * time.Second,
		5 * time.Second,
		8 * time.Second,
	}
	for {
		if ss != nil {
			fatalServer, err := m.runSigSession(ss)
			if m.meshCtx.Err() != nil || m.ctx.Err() != nil {
				return
			}
			if fatalServer {
				// mesh.loop already received the server "error" signal and is shutting down.
				<-m.meshCtx.Done()
				return
			}
			lastOnline = time.Now()
			m.post(event{sigDown: &sigDownEvent{ss: ss, err: err}})
			ss = nil
		}
		attempt := 0
		for {
			waitDur := backoffSteps[min(attempt, len(backoffSteps)-1)]
			attempt++
			select {
			case <-m.meshCtx.Done():
				return
			case <-m.ctx.Done():
				return
			case <-time.After(waitDur):
			}
			hello.User.Session = randomKey()
			nextSS, welcome, err := m.Client.dialAndWelcome(m.ctx, hello, false)
			if m.meshCtx.Err() != nil || m.ctx.Err() != nil {
				if nextSS != nil {
					nextSS.cancel()
					nextSS.c.CloseNow()
				}
				return
			}
			if err == nil {
				ss = nextSS
				m.post(event{sigUp: &sigUpEvent{ss: nextSS, welcome: welcome}})
				break
			}
			var fatal reject
			if errors.As(err, &fatal) {
				m.post(event{fatal: err})
				return
			}
			if time.Since(lastOnline) > 180*time.Second && !m.directActive.Load() {
				m.post(event{fatal: err})
				return
			}
		}
	}
}
func (m *mesh) loop(frames <-chan event) error {
	defer func() {
		for _, p := range m.peers {
			if p.pc != nil {
				go p.pc.Close()
			}
		}
	}()
	go func() {
		for {
			select {
			case <-m.meshCtx.Done():
				return
			case item := <-m.dupCh:
				if wait := time.Until(item.due); wait > 0 {
					timer := time.NewTimer(wait)
					select {
					case <-m.meshCtx.Done():
						timer.Stop()
						return
					case <-timer.C:
					}
				}
				m.post(event{dup: &item})
			}
		}
	}()
	tick := time.NewTicker(time.Second)
	defer tick.Stop()
	for {
		select {
		case <-m.ctx.Done():
			if m.curSig != nil {
				sendTimeout(context.Background(), m.curSig.c, Signal{Kind: "leave"}, 2*time.Second)
			}
			return m.ctx.Err()
		case <-m.tunnelClosed:
			m.tunnelClosed = nil
			m.tunnelDown = true
			m.status.Invite = ""
			m.status.Detail = "Tunnel closed. Existing direct connections can continue."
			m.report()
		case slot := <-m.Kick:
			if m.curSig != nil {
				_ = m.enqueueSignal(Signal{Kind: "kick", To: slot})
			}
		case e := <-frames:
			if err := m.process(e); err != nil {
				return err
			}
		case e := <-m.events:
			if err := m.process(e); err != nil {
				return err
			}
		case <-tick.C:
			now := time.Now()
			for i, p := range m.peers {
				if p.useDirect(now, m.canRelay()) {
					p.backoff = 0
					m.probe(p, false)
					continue
				}
				if m.canRelay() {
					m.probe(p, true)
					if p.ready() && p.preferRelay {
						if !p.lastDirectRx.IsZero() && now.Sub(p.lastDirectRx) > 2500*time.Millisecond {
							p.directProbeOK = 0
						}
						m.shadowDirectProbe(p)
					}
				}
				if i > m.me.Slot && !(m.canRelay() && m.RelayOnly) && m.curSig != nil && now.After(p.nextRetry) {
					st := webrtc.PeerConnectionStateNew
					if p.pc != nil {
						st = p.pc.ConnectionState()
					}
					stuck := p.pc == nil ||
						st == webrtc.PeerConnectionStateFailed ||
						st == webrtc.PeerConnectionStateClosed ||
						(st != webrtc.PeerConnectionStateConnected && st != webrtc.PeerConnectionStateDisconnected && now.Sub(p.since) > 40*time.Second)
					if stuck {
						if p.backoff == 0 {
							p.backoff = 10 * time.Second
						} else {
							p.backoff *= 2
							maxBackoff := 30 * time.Second
							if m.Home {
								maxBackoff = 120 * time.Second
							}
							if p.backoff > maxBackoff {
								p.backoff = maxBackoff
							}
						}
						p.nextRetry = now.Add(p.backoff)
						if err := m.connect(p.who, nil); err != nil {
							return err
						}
					}
				}
			}
			m.directActive.Store(m.hasDirectPeer(now))
			m.report()
		}
	}
}

type reject string

func (e reject) Error() string { return string(e) }

func (c *Client) dialAndWelcome(parent context.Context, h Signal, first bool) (*sigSession, Signal, error) {
	sctx, scancel := context.WithCancel(context.Background())
	timed, end := context.WithTimeout(parent, 25*time.Second)
	defer end()
	var conn *websocket.Conn
	var err error
	if c.Home {
		conn, err = c.route.dial(sctx, timed, c.outerHTTP)
	} else {
		conn, _, err = websocket.Dial(timed, c.Server, nil)
	}
	if err != nil {
		scancel()
		return nil, Signal{}, err
	}
	conn.SetReadLimit(65536)
	if err = send(timed, conn, h); err != nil {
		conn.CloseNow()
		scancel()
		return nil, Signal{}, err
	}
	var s Signal
	if err = wsjson.Read(timed, conn, &s); err != nil {
		conn.CloseNow()
		scancel()
		return nil, Signal{}, err
	}
	if s.Kind == "error" {
		conn.CloseNow()
		scancel()
		return nil, Signal{}, reject(s.Error)
	}
	if s.Kind != "welcome" || s.User.Slot < 1 || s.User.Slot > 8 || s.User.Session != h.User.Session || s.User.MAC != h.User.MAC || (!first && s.User.Slot != h.User.Slot) {
		conn.CloseNow()
		scancel()
		return nil, Signal{}, reject("Unexpected server response")
	}
	ss := &sigSession{
		c:       conn,
		ctx:     sctx,
		cancel:  scancel,
		sigTx:   make(chan Signal, 64),
		probeTx: make(chan []byte, 32),
		relayTx: make(chan []byte, 48),
	}
	return ss, s, nil
}

func (c *Client) Run(ctx context.Context) error {
	ctx, cancel := context.WithCancel(ctx)
	defer c.Adapter.Close()
	defer cancel()
	code := strings.ToUpper(strings.TrimSpace(c.Invite))
	if c.Create && c.route.public == "" {
		if c.ShortInvite && !c.Home {
			code = randomShortKey()
		} else {
			code = randomKey()
		}
	}
	if c.Home && !c.Create && c.route.public == "" {
		var err error
		c.route, code, err = parseHome(strings.TrimSpace(c.Invite))
		if err != nil {
			return err
		}
	}
	if !tokenRE.MatchString(code) && !shortInviteRE.MatchString(code) {
		return errors.New("Expected a valid GL-XXXX-XXXX or 26-character invitation code")
	}
	u, err := url.Parse(c.Server)
	if !c.Home && (err != nil || u.Hostname() == "" || u.User != nil || u.Scheme != "wss" && !c.loopback) {
		return errors.New("Use a secure wss:// server")
	}
	if pf, ok := c.Adapter.(preflightAdapter); ok {
		c.Report(Status{State: "Checking", Detail: "Checking virtual LAN adapter and subnet"})
		if err := pf.Preflight(ctx); err != nil {
			return reject(fmt.Sprintf("TAP: %v", err))
		}
	}
	var tunnelClosed <-chan struct{}
	if c.Home && c.Create && c.route.public == "" {
		tunnelClosed, err = c.prepareHome(ctx, code)
		if err != nil {
			return err
		}
	}
	key := mac(code, "peers:"+c.Password)
	instance := randomKey()
	hello := Signal{
		Kind:  "join",
		Room:  mac(code, "room"),
		Proof: mac(key, "admission"),
		Token: randomKey(),
		User: Member{
			Name:     c.Name,
			MAC:      c.Adapter.MAC().String(),
			Build:    c.Build,
			Faction:  c.Faction,
			Instance: instance,
		},
	}
	if c.Create {
		hello.Kind = "create"
		hello.HostKey = c.HostKey
	}

	c.Report(Status{State: "Connecting", Detail: "Authenticating room and joining signaling"})
	// Retry initial signaling handshake up to 3 times on transient ISP/tunnel blips.
	var ss *sigSession
	var welcome Signal
	initBackoffs := []time.Duration{0, 1500 * time.Millisecond, 3 * time.Second}
	for attempt, delay := range initBackoffs {
		if delay > 0 {
			select {
			case <-ctx.Done():
				return ctx.Err()
			case <-time.After(delay):
			}
		}
		hello.User.Session = randomKey()
		ss, welcome, err = c.dialAndWelcome(ctx, hello, true)
		if err == nil {
			break
		}
		if ctx.Err() != nil {
			return ctx.Err()
		}
		var fatal reject
		if errors.As(err, &fatal) || attempt == len(initBackoffs)-1 {
			return err
		}
	}

	hello.Kind = "resume"
	hello.HostKey = ""
	hello.User.Slot = welcome.User.Slot

	meshCtx, cancelMesh := context.WithCancel(context.Background())
	defer cancelMesh()
	m := &mesh{
		Client:       c,
		ctx:          ctx,
		meshCtx:      meshCtx,
		curSig:       ss,
		key:          key,
		me:           welcome.User,
		peers:        map[int]*link{},
		events:       make(chan event, 1024),
		dupCh:        make(chan dupItem, 64),
		tunnelClosed: tunnelClosed,
		hubRelay:     welcome.Relay,
	}
	if err := m.applyICE(welcome); err != nil {
		sendTimeout(context.Background(), ss.c, Signal{Kind: "leave"}, 2*time.Second)
		ss.cancel()
		ss.c.CloseNow()
		return err
	}

	c.Report(Status{State: "Configuring", Detail: "Waiting for Windows IPv4 assignment"})
	if err := c.Adapter.Configure(ctx, welcome.User.Slot); err != nil {
		sendTimeout(context.Background(), ss.c, Signal{Kind: "leave"}, 2*time.Second)
		ss.cancel()
		ss.c.CloseNow()
		return reject(fmt.Sprintf("TAP: %v", err))
	}

	frames := make(chan event, 128)
	go func() {
		for {
			b := make([]byte, 1600)
			n, err := c.Adapter.Read(b)
			var ev event
			if err != nil {
				ev.err = reject("TAP read: " + err.Error())
			} else {
				ev.data = b[:n]
			}
			select {
			case frames <- ev:
			case <-meshCtx.Done():
				return
			case <-ctx.Done():
				return
			}
			if err != nil {
				return
			}
		}
	}()

	m.status = Status{State: "Online", IP: IP(welcome.User.Slot).String(), Slot: welcome.User.Slot, Invite: code}
	if c.Home {
		m.status.Invite = c.route.ticket(code)
	} else if !m.canRelay() && len(welcome.TURN) == 0 {
		m.status.Detail = "Server has no TURN fallback"
	}

	go m.manageSignaling(ss, hello)
	return m.loop(frames)
}
