package lan

import (
	"bytes"
	"context"
	"encoding/binary"
	"fmt"
	"io"
	"net"
	"net/http/httptest"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/pion/logging"
	"github.com/pion/turn/v5"
	"github.com/pion/webrtc/v4"
)

type wire struct {
	in, out chan []byte
	done    chan struct{}
	id      byte
}

func (w *wire) MAC() net.HardwareAddr                { return net.HardwareAddr{2, 33, 1, 0, 0, w.id} }
func (w *wire) Configure(context.Context, int) error { return nil }
func (w *wire) Read(b []byte) (int, error) {
	select {
	case p := <-w.out:
		return copy(b, p), nil
	case <-w.done:
		return 0, io.EOF
	}
}
func (w *wire) Write(b []byte) (int, error) { w.in <- bytes.Clone(b); return len(b), nil }
func (w *wire) Close() error                { close(w.done); return nil }

type station struct {
	sync.Mutex
	s    Status
	w    *wire
	stop context.CancelFunc
	kick chan int
}

func (p *station) view() Status { p.Lock(); defer p.Unlock(); return p.s }
func start(t *testing.T, url string, id int, code, password string, relay bool, configure ...func(*webrtc.SettingEngine)) *station {
	ctx, cancel := context.WithCancel(context.Background())
	t.Cleanup(cancel)
	p := &station{w: &wire{make(chan []byte, 16), make(chan []byte, 16), make(chan struct{}), byte(id)}, stop: cancel, kick: make(chan int, 4)}
	c := Client{Settings: Settings{Server: url, Name: fmt.Sprint("P", id), Create: code == "", Invite: code, Password: password, HostKey: "key", RelayOnly: relay}, loopback: true, Adapter: p.w, Kick: p.kick}
	if len(configure) > 0 {
		c.configureNetwork = configure[0]
	}
	c.Report = func(s Status) { p.Lock(); p.s = s; p.Unlock() }
	go func() {
		err := c.Run(ctx)
		if ctx.Err() == nil {
			c.Report(Status{State: "Error", Detail: err.Error()})
		}
	}()
	return p
}
func wait(t *testing.T, p *station, fn func(Status) bool) {
	t.Helper()
	until := time.Now().Add(25 * time.Second)
	for time.Now().Before(until) {
		s := p.view()
		if fn(s) {
			return
		}
		if s.State == "Error" {
			t.Fatal(s.Detail)
		}
		time.Sleep(40 * time.Millisecond)
	}
	t.Fatalf("Timeout: %+v", p.view())
}
func online(s Status) bool { return s.State == "Online" }
func denied(s Status) bool { return s.State == "Error" }
func setup(t *testing.T, h *Hub) string {
	srv := httptest.NewServer(h)
	t.Cleanup(srv.Close)
	return "ws" + strings.TrimPrefix(srv.URL, "http") + "/v1"
}
func udp(src, dst int) []byte {
	f := make([]byte, 60)
	copy(f, []byte{255, 255, 255, 255, 255, 255})
	copy(f[6:], (&wire{id: byte(src)}).MAC())
	if dst != 15 {
		copy(f, (&wire{id: byte(dst)}).MAC())
	}
	f[12] = 8
	f[14] = 69
	f[17] = 46
	f[22] = 64
	f[23] = 17
	copy(f[26:], IP(src))
	copy(f[30:], IP(dst))
	binary.BigEndian.PutUint16(f[34:], 8086)
	binary.BigEndian.PutUint16(f[36:], 8086)
	f[39] = 26
	copy(f[42:], "lobby discovery")
	return f
}
func receive(t *testing.T, p *station, f []byte) {
	t.Helper()
	select {
	case b := <-p.w.in:
		if !bytes.Equal(b, f) {
			t.Fatal("different Ethernet payload")
		}
	case <-time.After(4 * time.Second):
		t.Fatal("frame timed out")
	}
}
func TestMesh(t *testing.T) {
	h := &Hub{HostKey: "key"}
	url := setup(t, h)
	host := start(t, url, 1, "", "p", false)
	wait(t, host, online)
	code := host.view().Invite
	wait(t, start(t, url, 9, code, "wrong", false), denied)
	peers := []*station{host}
	for n := 2; n <= 8; n++ {
		p := start(t, url, n, code, "p", false)
		wait(t, p, online)
		peers = append(peers, p)
		for _, x := range peers {
			wait(t, x, func(s Status) bool {
				if len(s.Players) != n {
					return false
				}
				for _, u := range s.Players {
					if u.Path != "Local" && u.Path != "Direct" {
						return false
					}
				}
				return true
			})
		}
		f := udp(n, 15)
		copy(f[30:], net.IPv4bcast.To4())
		p.w.out <- f
		for _, other := range peers[:n-1] {
			receive(t, other, f)
		}
		t.Logf("%d stations connected, broadcast delivered to %d", n, n-1)
	}
	wait(t, start(t, url, 9, code, "p", false), denied)
	for i, p := range peers {
		for j, q := range peers {
			if i != j {
				f := udp(i+1, j+1)
				p.w.out <- f
				receive(t, q, f)
			}
		}
	}
	wait(t, host, func(s Status) bool {
		return s.Players[1].Ping >= 0 && s.Players[1].Jitter >= 0 && s.Players[1].Loss >= 0
	})
	host.kick <- 8
	wait(t, peers[7], denied)
	wait(t, start(t, url, 10, code, "p", false), denied)
	wait(t, host, func(s Status) bool { return len(s.Players) == 7 && s.Locked })
}
func TestReconnect(t *testing.T) {
	h := &Hub{HostKey: "key"}
	url := setup(t, h)
	a := start(t, url, 1, "", "", false)
	wait(t, a, online)
	b := start(t, url, 2, a.view().Invite, "", false)
	ready := func(s Status) bool { return len(s.Players) == 2 && s.Players[0].Path == "Direct" }
	wait(t, b, ready)
	old := b.view().Players[1]
	h.mu.Lock()
	conn := h.rooms[mac(a.view().Invite, "room")].slots[2].live.c
	h.mu.Unlock()
	conn.CloseNow()
	wait(t, b, func(s Status) bool { return ready(s) && s.Players[1].Session != old.Session })
	f := udp(2, 1)
	b.w.out <- f
	receive(t, a, f)
}
func TestTURN(t *testing.T) {
	l, err := net.ListenPacket("udp4", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	secret := randomKey()
	srv, err := turn.NewServer(turn.ServerConfig{Realm: "test", AuthHandler: turn.LongTermTURNRESTAuthHandler(secret, logging.NewDefaultLoggerFactory().NewLogger("test")), PacketConnConfigs: []turn.PacketConnConfig{{PacketConn: l, RelayAddressGenerator: &turn.RelayAddressGeneratorStatic{RelayAddress: net.ParseIP("127.0.0.1"), Address: "127.0.0.1"}}}})
	if err != nil {
		t.Fatal(err)
	}
	defer srv.Close()
	url := setup(t, &Hub{HostKey: "key", TURN: []string{"turn:" + l.LocalAddr().String() + "?transport=udp"}, TurnSecret: secret})
	a := start(t, url, 1, "", "", true)
	wait(t, a, online)
	b := start(t, url, 2, a.view().Invite, "", true)
	wait(t, b, func(s Status) bool {
		return len(s.Players) == 2 && s.Players[0].Path == "Relay" && s.Players[0].Ping >= 0
	})
	f := udp(2, 15)
	b.w.out <- f
	receive(t, a, f)
}
func TestGuard(t *testing.T) {
	a, b := Member{Slot: 1, MAC: (&wire{id: 1}).MAC().String()}, Member{Slot: 2, MAC: (&wire{id: 2}).MAC().String()}
	if !Allowed(udp(1, 2), a, b, 0) {
		t.Fatal("unicast")
	}
	for _, i := range []int{6, 12, 14, 20, 26, 30, 36} {
		f := udp(1, 2)
		f[i] ^= 1
		if Allowed(f, a, b, 0) {
			t.Fatal("unsafe", i)
		}
	}
	f := udp(1, 2)
	copy(f, []byte{1, 0, 94, 0, 0, 1})
	copy(f[30:], []byte{239, 0, 0, 1})
	if !Allowed(f, a, b, 0) {
		t.Fatal("multicast")
	}
	f = udp(1, 2)
	f[23] = 6
	f[46] = 80
	if Allowed(f, a, b, 0) || !Allowed(f, a, b, 8086) {
		t.Fatal("TCP policy")
	}
}
