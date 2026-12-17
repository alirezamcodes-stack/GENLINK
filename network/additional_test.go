package lan

import (
	"context"
	"encoding/binary"
	"github.com/pion/turn/v5"
	"net"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"
)

func TestTURNOverTCP(t *testing.T) {
	listener, err := net.Listen("tcp4", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	secret := randomKey()
	srv, err := turn.NewServer(turn.ServerConfig{Realm: "test", AuthHandler: turn.LongTermTURNRESTAuthHandler(secret, nil),
		ListenerConfigs: []turn.ListenerConfig{{Listener: listener, RelayAddressGenerator: &turn.RelayAddressGeneratorStatic{RelayAddress: net.ParseIP("127.0.0.1"), Address: "127.0.0.1"}}}})
	if err != nil {
		t.Fatal(err)
	}
	defer srv.Close()
	url := setup(t, &Hub{HostKey: "key", TURN: []string{"turn:" + listener.Addr().String() + "?transport=tcp"}, TurnSecret: secret})
	a := start(t, url, 1, "", "", true)
	wait(t, a, online)
	b := start(t, url, 2, a.view().Invite, "", true)
	wait(t, b, func(s Status) bool {
		return len(s.Players) == 2 && s.Players[0].Path == "Relay" && s.Players[0].Ping >= 0
	})
	f := udp(2, 1)
	b.w.out <- f
	receive(t, a, f)
}
func TestRoomsAndLeave(t *testing.T) {
	h := &Hub{HostKey: "key"}
	url := setup(t, h)
	a := start(t, url, 1, "", "", false)
	wait(t, a, online)
	b := start(t, url, 2, a.view().Invite, "", false)
	c := start(t, url, 3, "", "", false)
	wait(t, c, online)
	d := start(t, url, 4, c.view().Invite, "", false)
	ready := func(s Status) bool { return len(s.Players) == 2 && s.Players[0].Path == "Direct" }
	wait(t, b, ready)
	wait(t, d, ready)
	f := udp(2, 15)
	b.w.out <- f
	receive(t, a, f)
	select {
	case <-d.w.in:
		t.Fatal("leak")
	case <-c.w.in:
		t.Fatal("leak")
	case <-time.After(500 * time.Millisecond):
	}
	b.stop()
	wait(t, a, func(s Status) bool { return len(s.Players) == 1 })
	wait(t, start(t, url, 2, a.view().Invite, "", false), ready)
	c.stop()
	wait(t, d, denied)
}
func TestStatefulTCP(t *testing.T) {
	a, b := Member{Slot: 1, MAC: (&wire{id: 1}).MAC().String()}, Member{Slot: 2, MAC: (&wire{id: 2}).MAC().String()}
	x, y := make(flows), make(flows)
	syn, reply := udp(1, 2), udp(2, 1)
	for _, f := range [][]byte{syn, reply} {
		f[23] = 6
		f[46] = 80
	}
	syn[47] = 2
	reply[47] = 18
	binary.BigEndian.PutUint16(syn[34:], 53000)
	binary.BigEndian.PutUint16(reply[36:], 53000)
	if check(reply, b, a, 8086, x, false) {
		t.Fatal("Unsolicited TCP")
	}
	if !check(syn, a, b, 8086, x, true) || !check(syn, a, b, 8086, y, false) || !check(reply, b, a, 8086, y, true) || !check(reply, b, a, 8086, x, false) {
		t.Fatal("TCP handshake")
	}
}
func TestGeneralsPortsAndICMP(t *testing.T) {
	a, b := Member{Slot: 1, MAC: (&wire{id: 1}).MAC().String()}, Member{Slot: 2, MAC: (&wire{id: 2}).MAC().String()}
	// UDP 8086-8094 (Generals / Zero Hour / mods)
	for _, port := range []uint16{8086, 8087, 8088, 8094} {
		f := udp(1, 2)
		binary.BigEndian.PutUint16(f[34:], port)
		binary.BigEndian.PutUint16(f[36:], port)
		if !Allowed(f, a, b, 0) {
			t.Fatalf("UDP game port %d should be allowed", port)
		}
	}
	// Ephemeral -> 8088 stateful UDP flow
	x, y := make(flows), make(flows)
	req, resp := udp(1, 2), udp(2, 1)
	binary.BigEndian.PutUint16(req[34:], 51234)
	binary.BigEndian.PutUint16(req[36:], 8088)
	binary.BigEndian.PutUint16(resp[34:], 8088)
	binary.BigEndian.PutUint16(resp[36:], 51234)
	if check(resp, b, a, 0, x, false) {
		t.Fatal("Unsolicited UDP reply should be blocked")
	}
	if !check(req, a, b, 0, x, true) || !check(req, a, b, 0, y, false) || !check(resp, b, a, 0, y, true) || !check(resp, b, a, 0, x, false) {
		t.Fatal("Stateful UDP game flow failed")
	}
	// ICMP echo request & reply between virtual peers
	icmp := udp(1, 2)
	icmp[23] = 1
	icmp[34] = 8
	icmp[35] = 0
	if !Allowed(icmp, a, b, 0) {
		t.Fatal("ICMP echo request should be allowed")
	}
	icmp[34] = 0
	if !Allowed(icmp, a, b, 0) {
		t.Fatal("ICMP echo reply should be allowed")
	}
	// ICMP broadcast must stay rejected
	icmpBcast := udp(1, 15)
	icmpBcast[23] = 1
	icmpBcast[34] = 8
	icmpBcast[35] = 0
	if Allowed(icmpBcast, a, b, 0) {
		t.Fatal("ICMP broadcast should be rejected")
	}
}
func TestConnectPreservesPeerState(t *testing.T) {
	a := Member{Slot: 1, MAC: (&wire{id: 1}).MAC().String(), Session: "AAAAAAAAAAAAAAAAAAAAAAAAAA"}
	b := Member{Slot: 2, MAC: (&wire{id: 2}).MAC().String(), Session: "BBBBBBBBBBBBBBBBBBBBBBBBBB"}
	m := &mesh{
		Client: &Client{Settings: Settings{Home: true}, loopback: true},
		ctx:    t.Context(),
		key:    "testkey",
		me:     a,
		peers:  map[int]*link{},
		events: make(chan event, 64),
	}
	now := time.Now()
	p := &link{who: b, ping: 42, jitter: 3, lastAck: now, viaHost: true, flows: make(flows)}
	p.flows[flow{17, 50000, 8088}] = now.Add(time.Minute)
	m.peers[2] = p
	if err := m.connect(b, nil); err != nil {
		t.Fatal(err)
	}
	defer func() {
		if m.peers[2].pc != nil {
			m.peers[2].pc.Close()
		}
	}()
	if m.peers[2] != p {
		t.Fatal("connect replaced peer link instead of preserving relay state")
	}
	if p.ping != 42 || !p.lastAck.Equal(now) || p.path(true) != "Host relay" || p.path(false) != "Relay" || len(p.flows) != 1 {
		t.Fatalf("peer relay state wiped: ping=%d path=%s flows=%d", p.ping, p.path(true), len(p.flows))
	}
}
func TestRejoinAfterCrash(t *testing.T) {
	h := &Hub{HostKey: "key"}
	url := setup(t, h)
	a := start(t, url, 1, "", "", false)
	wait(t, a, online)
	b := start(t, url, 2, a.view().Invite, "", false)
	ready := func(s Status) bool { return len(s.Players) == 2 && s.Players[0].Path == "Direct" }
	wait(t, b, ready)
	// Simulate abrupt crash without sending leave: drop socket first so server enters 90s grace with p.live == nil.
	h.mu.Lock()
	r := h.rooms[mac(a.view().Invite, "room")]
	conn := r.slots[2].live.c
	h.mu.Unlock()
	conn.CloseNow()
	b.stop()
	deadline := time.Now().Add(3 * time.Second)
	for time.Now().Before(deadline) {
		h.mu.Lock()
		dead := r.slots[2] != nil && r.slots[2].live == nil
		h.mu.Unlock()
		if dead {
			break
		}
		time.Sleep(20 * time.Millisecond)
	}
	h.mu.Lock()
	if r.slots[2] == nil || r.slots[2].live != nil {
		h.mu.Unlock()
		t.Fatal("expected disconnected seat in grace window")
	}
	h.mu.Unlock()
	// Re-open with same MAC (id=2) and fresh join token — must reclaim dead seat cleanly.
	b2 := start(t, url, 2, a.view().Invite, "", false)
	wait(t, b2, ready)
}
func TestAdaptiveDedupAndRedundancy(t *testing.T) {
	var p link
	if !p.acceptSeq(1) || p.acceptSeq(1) {
		t.Fatal("initial seq or immediate dup")
	}
	if !p.acceptSeq(2) || p.acceptSeq(1) {
		t.Fatal("seq 2 or past dup")
	}
	// Simulate seq 3 dropped initially, seq 4 arrives, then delayed copy of seq 3 recovers.
	if !p.acceptSeq(4) || !p.acceptSeq(3) || p.acceptSeq(3) || p.acceptSeq(4) {
		t.Fatal("out-of-order recovery failed")
	}
	// Jump ahead by 100, stale seq 4 must be rejected.
	if !p.acceptSeq(104) || p.acceptSeq(4) || !p.acceptSeq(100) || p.acceptSeq(100) {
		t.Fatal("sliding window boundary failed")
	}
	// uint32 wrap-around near 0xFFFFFFFF.
	var w link
	if !w.acceptSeq(0xFFFFFFFE) || !w.acceptSeq(0xFFFFFFFF) || !w.acceptSeq(0) || !w.acceptSeq(1) {
		t.Fatal("wrap-around forward failed")
	}
	if w.acceptSeq(0xFFFFFFFF) || w.acceptSeq(0) {
		t.Fatal("wrap-around dup not rejected")
	}
	// Verify redundancy policy: clean link avoids overhead on game UDP, lossy link protects small frames.
	u := udp(1, 2)
	if shouldRedundant(u, 0) || shouldRedundant(u, -1) || shouldRedundant(u, 4) {
		t.Fatal("clean unicast UDP should not trigger redundancy")
	}
	if !shouldRedundant(u, 5) {
		t.Fatal("lossy small unicast UDP should trigger redundancy")
	}
	bcast := udp(1, 15)
	if shouldRedundant(bcast, 0) || !shouldRedundant(bcast, 3) {
		t.Fatal("broadcast redundancy threshold wrong")
	}
	arp := make([]byte, 42)
	arp[12], arp[13] = 0x08, 0x06
	if !shouldRedundant(arp, 0) {
		t.Fatal("ARP should always be protected")
	}
}
func TestTunnelCloseKeepsDirectAlive(t *testing.T) {
	// Verify that if the Cloudflare Quick Tunnel dies mid-match, both Host and Guest
	// keep their active Direct WebRTC match running without disconnecting.
	var originAddr string
	proxy := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, req *http.Request) {
		c, err := net.Dial("tcp4", originAddr)
		if err != nil {
			http.Error(w, err.Error(), 502)
			return
		}
		defer c.Close()
		if err := req.Write(c); err != nil {
			return
		}
		hj, ok := w.(http.Hijacker)
		if !ok {
			return
		}
		cc, brw, err := hj.Hijack()
		if err != nil {
			return
		}
		defer cc.Close()
		go func() {
			buf := make([]byte, 16384)
			for {
				n, e := brw.Read(buf)
				if n > 0 {
					c.Write(buf[:n])
				}
				if e != nil {
					c.Close()
					return
				}
			}
		}()
		buf := make([]byte, 16384)
		for {
			n, e := c.Read(buf)
			if n > 0 {
				cc.Write(buf[:n])
			}
			if e != nil {
				return
			}
		}
	}))
	defer proxy.Close()
	outerHTTP := proxy.Client()
	tr := outerHTTP.Transport.(*http.Transport)
	tr.TLSClientConfig.InsecureSkipVerify = true
	baseDial := tr.DialContext
	tr.DialContext = func(ctx context.Context, network, addr string) (net.Conn, error) {
		return baseDial(ctx, "tcp4", strings.TrimPrefix(proxy.URL, "https://"))
	}

	tunnelClosed := make(chan struct{})
	pub := func(ctx context.Context, origin string) (string, <-chan struct{}, error) {
		originAddr = strings.TrimPrefix(origin, "http://")
		return "tunnel-drop-test.trycloudflare.com", tunnelClosed, nil
	}

	startHome := func(id int, create bool, invite string) *station {
		ctx, cancel := context.WithCancel(context.Background())
		t.Cleanup(cancel)
		p := &station{w: &wire{make(chan []byte, 32), make(chan []byte, 32), make(chan struct{}), byte(id)}, stop: cancel, kick: make(chan int, 4)}
		c := Client{
			Settings:  Settings{Home: true, Name: "P" + string(rune('0'+id)), Create: create, Invite: invite},
			Adapter:   p.w,
			Publish:   pub,
			outerHTTP: outerHTTP,
			loopback:  true,
			Report:    func(s Status) { p.Lock(); p.s = s; p.Unlock() },
		}
		go func() {
			err := c.Run(ctx)
			if ctx.Err() == nil {
				c.Report(Status{State: "Error", Detail: err.Error()})
			}
		}()
		return p
	}

	host := startHome(1, true, "")
	wait(t, host, online)
	guest := startHome(2, false, host.view().Invite)
	wait(t, guest, func(s Status) bool { return len(s.Players) == 2 && s.Players[0].Path == "Direct" && s.Players[0].Ping >= 0 })

	// Kill the temporary Cloudflare tunnel completely mid-match!
	close(tunnelClosed)
	proxy.Close()

	// Wait 1.5s and verify BOTH Host and Guest remain Online over Direct and pass game UDP frames.
	time.Sleep(1500 * time.Millisecond)
	if host.view().State != "Online" || guest.view().State != "Online" {
		t.Fatalf("Direct session dropped when tunnel closed: host=%+v guest=%+v", host.view(), guest.view())
	}
	f1 := udp(1, 2)
	host.w.out <- f1
	receive(t, guest, f1)
	f2 := udp(2, 1)
	guest.w.out <- f2
	receive(t, host, f2)
}

func TestFactionValidationAndPropagation(t *testing.T) {
	if !validFaction("") || !validFaction("ember") || !validFaction("usa") || !validFaction("china") || !validFaction("gla") {
		t.Fatal("valid factions rejected")
	}
	for _, bad := range []string{"admin", "USA", "gla;rm", "x", "aaaaaaaaaaaaaaaaaa"} {
		if validFaction(bad) {
			t.Fatalf("invalid faction %q accepted", bad)
		}
	}
	ts := httptest.NewServer(&Hub{HostKey: "secret"})
	defer ts.Close()
	url := "ws" + strings.TrimPrefix(ts.URL, "http") + "/v1"

	launch := func(id int, create bool, invite, faction string) *station {
		ctx, cancel := context.WithCancel(context.Background())
		t.Cleanup(cancel)
		p := &station{w: &wire{make(chan []byte, 32), make(chan []byte, 32), make(chan struct{}), byte(id)}, stop: cancel, kick: make(chan int, 4)}
		c := Client{
			Settings: Settings{Server: url, Name: "P" + string(rune('0'+id)), Create: create, Invite: invite, HostKey: "secret", Faction: faction},
			Adapter:  p.w,
			loopback: true,
			Report:   func(s Status) { p.Lock(); p.s = s; p.Unlock() },
		}
		go func() {
			err := c.Run(ctx)
			if ctx.Err() == nil {
				c.Report(Status{State: "Error", Detail: err.Error()})
			}
		}()
		return p
	}

	host := launch(1, true, "", "usa")
	wait(t, host, online)
	guest := launch(2, false, host.view().Invite, "gla")
	wait(t, guest, func(s Status) bool { return len(s.Players) == 2 && s.Players[0].Faction == "usa" && s.Players[1].Faction == "gla" })
	wait(t, host, func(s Status) bool { return len(s.Players) == 2 && s.Players[0].Faction == "usa" && s.Players[1].Faction == "gla" })

	// Invalid faction string must be rejected by Hub
	bad := launch(3, false, host.view().Invite, "evil<script>")
	wait(t, bad, func(s Status) bool { return s.State == "Error" })
}

func TestShortInviteCode(t *testing.T) {
	h := &Hub{Home: true, AllowPublicCreate: true}
	url := setup(t, h)
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	mk := func(id int, create bool, invite string) *station {
		p := &station{w: &wire{make(chan []byte, 32), make(chan []byte, 32), make(chan struct{}), byte(id)}, stop: cancel, kick: make(chan int, 4)}
		c := Client{
			Settings: Settings{Server: url, Name: "S" + string(rune('0'+id)), Create: create, Invite: invite, ShortInvite: create},
			Adapter:  p.w,
			loopback: true,
			Report:   func(s Status) { p.Lock(); p.s = s; p.Unlock() },
		}
		go func() { _ = c.Run(ctx) }()
		return p
	}
	host := mk(1, true, "")
	wait(t, host, online)
	inv := host.view().Invite
	if len(inv) != 8 || !shortInviteRE.MatchString(inv) {
		t.Fatalf("expected 8-char short invite, got %q", inv)
	}
	guest := mk(2, false, inv)
	wait(t, guest, func(s Status) bool { return len(s.Players) == 2 })
	wait(t, host, func(s Status) bool { return len(s.Players) == 2 })
}
