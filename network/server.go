package lan

import (
	"context"
	"crypto/hmac"
	"crypto/sha1" // coturn TURN REST credential format
	"encoding/base64"
	"encoding/json"
	"fmt"
	"net"
	"net/http"
	"regexp"
	"strings"
	"sync"
	"time"
	"unicode"

	"github.com/coder/websocket"
	"github.com/coder/websocket/wsjson"
	"golang.org/x/time/rate"
)

type Hub struct {
	Home                bool
	AllowPublicCreate   bool
	HostKey, TurnSecret string
	STUN, TURN          []string
	Grace               time.Duration
	mu                  sync.Mutex
	rooms               map[string]*room
}
type room struct {
	proof  string
	locked bool
	slots  [9]*seat
}
type seat struct {
	user  Member
	token string
	live  *socket
}
type socket struct {
	c      *websocket.Conn
	q      chan Signal
	probes chan []byte
	frames chan []byte
}

func (s *socket) push(m Signal) {
	select {
	case s.q <- m:
	default:
		go s.c.CloseNow()
	}
}

var tokenRE = regexp.MustCompile("^[A-Z2-7]{26}$")
var shortInviteRE = regexp.MustCompile("^[A-HJ-NP-Z2-9]{8}$")
var digestRE = regexp.MustCompile("^[0-9a-f]{64}$")

func validFaction(f string) bool {
	switch f {
	case "", "ember", "usa", "china", "gla":
		return true
	}
	return false
}
func valid(m Signal) bool {
	hw, err := net.ParseMAC(m.User.MAC)
	return err == nil && len(hw) == 6 && hw[0]&1 == 0 && tokenRE.MatchString(m.Token) &&
		tokenRE.MatchString(m.User.Session) && (m.User.Instance == "" || tokenRE.MatchString(m.User.Instance)) &&
		digestRE.MatchString(m.Room) && digestRE.MatchString(m.Proof) &&
		len(m.User.Build) <= 64 && validFaction(m.User.Faction) &&
		len(m.User.Name) <= 64 && strings.TrimSpace(m.User.Name) != "" && strings.IndexFunc(m.User.Name, unicode.IsControl) < 0
}
func (r *room) update() {
	state := Signal{Kind: "roster", Locked: r.locked, Roster: []Member{}}
	for _, p := range r.slots {
		if p != nil {
			state.Roster = append(state.Roster, p.user)
		}
	}
	for _, p := range r.slots {
		if p != nil && p.live != nil {
			p.live.push(state)
		}
	}
}
func (h *Hub) admit(m Signal, s *socket) (*room, int, string) {
	h.mu.Lock()
	defer h.mu.Unlock()
	if !valid(m) {
		return nil, 0, "Invalid credentials, name or Ethernet address"
	}
	if h.rooms == nil {
		h.rooms = map[string]*room{}
	}
	r := h.rooms[m.Room]
	i := 0
	switch m.Kind {
	case "create":
		if (!h.AllowPublicCreate && !equal(h.HostKey, m.HostKey)) || r != nil || len(h.rooms) >= 128 {
			return nil, 0, "Creation denied. Check the server host key or capacity."
		}
		r = &room{proof: m.Proof}
		h.rooms[m.Room] = r
		i = 1
	case "resume", "join":
		if r == nil || !equal(r.proof, m.Proof) {
			return nil, 0, "Room expired or incorrect invitation / password"
		}
		for j, p := range r.slots {
			if p == nil {
				if j >= 2 && i == 0 && m.Kind == "join" {
					i = j
				}
				continue
			}
			if equal(p.token, m.Token) && m.Kind == "resume" {
				if p.live != nil {
					go p.live.c.CloseNow()
				}
				i = j
				break
			}
			if p.user.MAC == m.User.MAC {
				if p.live == nil && m.Kind == "join" && j >= 2 && !r.locked {
					i = j
					break
				}
				return nil, 0, "Ethernet address already in room"
			}
		}
		if m.Kind == "join" && r.locked {
			return nil, 0, "Room locked after player removal"
		}
		if i == 0 {
			return nil, 0, "Room full or reconnection window expired"
		}
	default:
		return nil, 0, "Invalid request"
	}
	m.User.Slot = i
	r.slots[i] = &seat{m.User, m.Token, s}
	w := Signal{Kind: "welcome", User: m.User, STUN: h.STUN, TURN: h.TURN, Relay: h.Home}
	if len(h.TURN) > 0 {
		w.Username = fmt.Sprintf("%d:%s", time.Now().Add(12*time.Hour).Unix(), randomKey())
		hash := hmac.New(sha1.New, []byte(h.TurnSecret))
		hash.Write([]byte(w.Username))
		w.Credential = base64.StdEncoding.EncodeToString(hash.Sum(nil))
	}
	s.push(w)
	r.update()
	return r, i, ""
}
func (h *Hub) remove(id string, r *room, i int) {
	r.slots[i] = nil
	if i == 1 {
		delete(h.rooms, id)
		for _, p := range r.slots {
			if p != nil && p.live != nil {
				p.live.push(Signal{Kind: "error", Error: "Host closed the room"})
			}
		}
	} else {
		r.update()
	}
}
func (h *Hub) depart(id string, r *room, i int, s *socket, leave bool) {
	h.mu.Lock()
	defer h.mu.Unlock()
	p := r.slots[i]
	if h.rooms[id] != r || p == nil || p.live != s {
		return
	}
	if leave {
		h.remove(id, r, i)
		return
	}
	p.live = nil
	grace := h.Grace
	if grace == 0 {
		grace = 180 * time.Second
	}
	time.AfterFunc(grace, func() {
		h.mu.Lock()
		defer h.mu.Unlock()
		if h.rooms[id] == r && r.slots[i] == p && p.live == nil {
			h.remove(id, r, i)
		}
	})
}
func (h *Hub) route(id string, r *room, i int, s *socket, m Signal) bool {
	h.mu.Lock()
	defer h.mu.Unlock()
	if h.rooms[id] != r || r.slots[i] == nil || r.slots[i].live != s {
		return false
	}
	if m.To < 1 || m.To > 8 || m.To == i {
		return true
	}
	p := r.slots[m.To]
	if p == nil {
		return true
	}
	if m.Kind == "kick" && i == 1 {
		r.locked = true
		if p.live != nil {
			p.live.push(Signal{Kind: "error", Error: "Removed by host"})
		}
		h.remove(id, r, m.To)
	} else if m.Kind == "sdp" && p.live != nil && tokenRE.MatchString(m.Epoch) && digestRE.MatchString(m.Signature) {
		p.live.push(Signal{Kind: "sdp", From: i, To: m.To, SDP: m.SDP, Signature: m.Signature, Epoch: m.Epoch})
	}
	return true
}

func (h *Hub) ServeHTTP(w http.ResponseWriter, req *http.Request) {
	if req.URL.Path == "/health" || req.URL.Path == "/" {
		w.Write([]byte("ok\n"))
		return
	}
	if req.URL.Path != "/v1" || req.Header.Get("Origin") != "" {
		http.NotFound(w, req)
		return
	}
	c, err := websocket.Accept(w, req, nil)
	if err != nil {
		return
	}
	defer c.CloseNow()
	c.SetReadLimit(65536)
	ctx, cancel := context.WithCancel(req.Context())
	defer cancel()
	deadline, stop := context.WithTimeout(ctx, 10*time.Second)
	var m Signal
	err = wsjson.Read(deadline, c, &m)
	stop()
	if err != nil {
		return
	}
	s := &socket{c, make(chan Signal, 64), make(chan []byte, 32), make(chan []byte, 64)}
	r, i, reason := h.admit(m, s)
	if reason != "" {
		send(ctx, c, Signal{Kind: "error", Error: reason})
		return
	}
	leave := false
	defer func() { h.depart(m.Room, r, i, s, leave) }()
	go func() {
		defer c.CloseNow()
		for {
			// Prioritize signaling and latency probes ahead of bulk game frames.
			select {
			case msg := <-s.q:
				if send(ctx, c, msg) != nil || msg.Kind == "error" {
					return
				}
				continue
			case probe := <-s.probes:
				if writePacket(ctx, c, probe) != nil {
					return
				}
				continue
			default:
			}
			select {
			case <-ctx.Done():
				return
			case msg := <-s.q:
				if send(ctx, c, msg) != nil || msg.Kind == "error" {
					return
				}
			case probe := <-s.probes:
				if writePacket(ctx, c, probe) != nil {
					return
				}
			case packet := <-s.frames:
				if writePacket(ctx, c, packet) != nil {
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
			case <-ctx.Done():
				return
			case <-t.C:
				wait, end := context.WithTimeout(ctx, 15*time.Second)
				err := c.Ping(wait)
				end()
				if err != nil {
					c.CloseNow()
					return
				}
			}
		}
	}()
	limit := rate.NewLimiter(12, 48)
	packets := rate.NewLimiter(3000, 512)
	for {
		var a Signal
		kind, data, e := c.Read(ctx)
		if e != nil {
			return
		}
		if kind == websocket.MessageBinary && h.Home {
			if len(data) < 2 || len(data) > 1521 || data[0] < 1 || data[0] > 8 {
				return
			}
			if !packets.Allow() {
				continue
			}
			h.forward(m.Room, r, i, s, data)
			continue
		}
		if kind != websocket.MessageText || !limit.Allow() || json.Unmarshal(data, &a) != nil {
			return
		}
		if a.Kind == "leave" {
			leave = true
			return
		}
		if !h.route(m.Room, r, i, s, a) {
			return
		}
	}
}

func writePacket(ctx context.Context, c *websocket.Conn, b []byte) error {
	timeout, cancel := context.WithTimeout(ctx, 15*time.Second)
	defer cancel()
	return c.Write(timeout, websocket.MessageBinary, b)
}

func (h *Hub) forward(id string, r *room, from int, s *socket, b []byte) {
	h.mu.Lock()
	defer h.mu.Unlock()
	dst := int(b[0])
	if h.rooms[id] != r || r.slots[from] == nil || r.slots[from].live != s || dst == from {
		return
	}
	p := r.slots[dst]
	if p == nil || p.live == nil {
		return
	}
	b[0] = byte(from)
	// Probes (type 1/2) take priority channel so latency stays accurate under congestion.
	if len(b) == 14 && (b[1] == 1 || b[1] == 2) {
		select {
		case p.live.probes <- b:
		default:
			select {
			case <-p.live.probes:
			default:
			}
			select {
			case p.live.probes <- b:
			default:
			}
		}
		return
	}
	// Drop-oldest when congested so game traffic always delivers fresh frames first.
	select {
	case p.live.frames <- b:
	default:
		select {
		case <-p.live.frames:
		default:
		}
		select {
		case p.live.frames <- b:
		default:
		}
	}
}
