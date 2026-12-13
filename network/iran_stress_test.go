package lan

import (
	"context"
	"encoding/binary"
	"fmt"
	"net"
	"net/http"
	"net/http/httptest"
	"os"
	"strings"
	"sync/atomic"
	"testing"
	"time"

	"github.com/pion/logging"
	"github.com/pion/transport/v5/vnet"
	"github.com/pion/turn/v5"
	"github.com/pion/webrtc/v4"
)

func gameFrame(src, dst int, seq uint32) []byte {
	f := make([]byte, 120)
	copy(f, (&wire{id: byte(dst)}).MAC())
	copy(f[6:], (&wire{id: byte(src)}).MAC())
	f[12] = 8
	f[14] = 69
	binary.BigEndian.PutUint16(f[16:], uint16(len(f)-14))
	f[22] = 64
	f[23] = 17
	copy(f[26:], IP(src))
	copy(f[30:], IP(dst))
	binary.BigEndian.PutUint16(f[34:], 8088)
	binary.BigEndian.PutUint16(f[36:], 8088)
	binary.BigEndian.PutUint16(f[38:], uint16(len(f)-34))
	binary.BigEndian.PutUint32(f[42:], seq)
	return f
}

type impairedNet struct {
	wan    *vnet.Router
	lossA  *vnet.LossFilter
	lossB  *vnet.LossFilter
	delayA *vnet.DelayFilter
	delayB *vnet.DelayFilter
	cfgA   func(*webrtc.SettingEngine)
	cfgB   func(*webrtc.SettingEngine)
	stun   string
}

func makeImpairedWAN(t *testing.T, oneWayDelay time.Duration, oneWayLoss int) *impairedNet {
	t.Helper()
	must := func(err error) {
		t.Helper()
		if err != nil {
			t.Fatal(err)
		}
	}
	log := logging.NewDefaultLoggerFactory()
	wan, err := vnet.NewRouter(&vnet.RouterConfig{CIDR: "0.0.0.0/0", LoggerFactory: log})
	must(err)

	// STUN server on WAN
	stunNic, err := vnet.NewNet(&vnet.NetConfig{StaticIPs: []string{"203.0.113.1"}})
	must(err)
	must(wan.AddNet(stunNic))

	mkPeer := func(pub, priv string) (*vnet.DelayFilter, *vnet.LossFilter, func(*webrtc.SettingEngine)) {
		nat := &vnet.NATType{
			MappingBehavior:   vnet.EndpointIndependent,
			FilteringBehavior: vnet.EndpointIndependent,
		}
		router, e := vnet.NewRouter(&vnet.RouterConfig{StaticIPs: []string{pub}, CIDR: priv + "/24", NATType: nat, LoggerFactory: log})
		must(e)
		nic, e := vnet.NewNet(&vnet.NetConfig{StaticIPs: []string{priv}})
		must(e)
		df, e := vnet.NewDelayFilter(nic, vnet.WithDelay(oneWayDelay))
		must(e)
		t.Cleanup(func() { _ = df.Close() })
		lf, e := vnet.NewLossFilter(df, oneWayLoss)
		must(e)
		must(router.AddNet(lf))
		must(wan.AddRouter(router))
		return df, lf, func(se *webrtc.SettingEngine) {
			se.SetNet(nic)
			se.SetIncludeLoopbackCandidate(false)
		}
	}

	dA, lA, cfgA := mkPeer("198.51.100.1", "192.168.10.2")
	dB, lB, cfgB := mkPeer("192.0.2.1", "192.168.20.2")
	must(wan.Start())
	t.Cleanup(func() { _ = wan.Stop() })

	sock, err := stunNic.ListenPacket("udp", "203.0.113.1:3478")
	must(err)
	srv, err := turn.NewServer(turn.ServerConfig{
		Realm:       "test",
		AuthHandler: turn.LongTermTURNRESTAuthHandler("unused", nil),
		PacketConnConfigs: []turn.PacketConnConfig{{
			PacketConn:            sock,
			RelayAddressGenerator: &turn.RelayAddressGeneratorStatic{RelayAddress: net.ParseIP("203.0.113.1"), Address: "0.0.0.0", Net: stunNic},
		}},
	})
	must(err)
	t.Cleanup(func() { _ = srv.Close() })

	return &impairedNet{
		wan: wan, lossA: lA, lossB: lB, delayA: dA, delayB: dB,
		cfgA: cfgA, cfgB: cfgB, stun: "stun:203.0.113.1:3478",
	}
}

func startCustom(t *testing.T, cfg Settings, id int, configure func(*webrtc.SettingEngine), outer *http.Client, pub Publisher) *station {
	ctx, cancel := context.WithCancel(context.Background())
	t.Cleanup(cancel)
	p := &station{w: &wire{make(chan []byte, 512), make(chan []byte, 512), make(chan struct{}), byte(id)}, stop: cancel, kick: make(chan int, 4)}
	c := Client{
		Settings:         cfg,
		Adapter:          p.w,
		Kick:             p.kick,
		Publish:          pub,
		outerHTTP:        outer,
		loopback:         true,
		configureNetwork: configure,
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

func measureStream(sender, receiver *station, srcSlot, dstSlot int, duration time.Duration, interval time.Duration) (sent, received int, maxGap time.Duration, avgGap time.Duration) {
	// Drain receiver first
	for {
		select {
		case <-receiver.w.in:
		default:
			goto drained
		}
	}
drained:
	done := make(chan struct{})
	var rxCount atomic.Int64
	var maxGapNs atomic.Int64
	var gapSumNs atomic.Int64
	var gapCount atomic.Int64

	go func() {
		last := time.Now()
		for {
			select {
			case <-done:
				return
			case b := <-receiver.w.in:
				if len(b) >= 46 && b[23] == 17 && binary.BigEndian.Uint16(b[36:]) == 8088 {
					now := time.Now()
					gap := now.Sub(last)
					last = now
					rxCount.Add(1)
					gapSumNs.Add(gap.Nanoseconds())
					gapCount.Add(1)
					for {
						cur := maxGapNs.Load()
						if gap.Nanoseconds() <= cur || maxGapNs.CompareAndSwap(cur, gap.Nanoseconds()) {
							break
						}
					}
				}
			}
		}
	}()

	startTime := time.Now()
	tick := time.NewTicker(interval)
	defer tick.Stop()
	var seq uint32
	for time.Since(startTime) < duration {
		<-tick.C
		seq++
		select {
		case sender.w.out <- gameFrame(srcSlot, dstSlot, seq):
			sent++
		default:
		}
	}
	time.Sleep(350 * time.Millisecond)
	close(done)
	received = int(rxCount.Load())
	maxGap = time.Duration(maxGapNs.Load())
	if c := gapCount.Load(); c > 0 {
		avgGap = time.Duration(gapSumNs.Load() / c)
	}
	return
}

func TestIranNetworkBaseline(t *testing.T) {
	if os.Getenv("WARFYNX_IRAN_STRESS") != "1" {
		t.Skip("set WARFYNX_IRAN_STRESS=1 to run simulated Iran ISP stress tests")
	}

	// Scenario 1 & 2: High latency (~185ms RTT) + 10% and 15% one-way packet loss
	for _, tc := range []struct {
		name     string
		oneWayMs int
		lossPct  int
	}{
		{"Ping185ms_Loss10pct", 92, 10},
		{"Ping195ms_Loss15pct", 97, 15},
	} {
		t.Run(tc.name, func(t *testing.T) {
			imp := makeImpairedWAN(t, time.Duration(tc.oneWayMs)*time.Millisecond, tc.lossPct)
			h := &Hub{HostKey: "key", STUN: []string{imp.stun}}
			url := setup(t, h)
			t0 := time.Now()
			a := startCustom(t, Settings{Server: url, Name: "Host", Create: true, HostKey: "key"}, 1, imp.cfgA, nil, nil)
			wait(t, a, online)
			b := startCustom(t, Settings{Server: url, Name: "Guest", Invite: a.view().Invite}, 2, imp.cfgB, nil, nil)
			wait(t, b, func(s Status) bool { return len(s.Players) == 2 && s.Players[0].Path == "Direct" && s.Players[0].Ping >= 0 })
			connectDur := time.Since(t0)

			// Let probes accumulate for 5s
			time.Sleep(5 * time.Second)
			sent, rx, maxGap, avgGap := measureStream(a, b, 1, 2, 5*time.Second, 40*time.Millisecond)
			st := a.view()
			var p2 Player
			for _, p := range st.Players {
				if p.Slot == 2 {
					p2 = p
				}
			}
			t.Logf("[%s] ConnectTime=%v | Path=%s Ping=%dms Jitter=%dms ReportedLoss=%d%% | GameUDP: sent=%d rx=%d (%.1f%% delivered) maxGap=%v avgGap=%v",
				tc.name, connectDur.Round(time.Millisecond), p2.Path, p2.Ping, p2.Jitter, p2.Loss,
				sent, rx, float64(rx)*100/float64(max(1, sent)), maxGap.Round(time.Millisecond), avgGap.Round(time.Millisecond))
		})
	}

	// Scenario 3: Signaling WebSocket 1-second blip while Direct P2P Zero Hour game is running at ~185ms RTT
	t.Run("SignalingBlip_DuringDirectGame_185ms", func(t *testing.T) {
		imp := makeImpairedWAN(t, 92*time.Millisecond, 2)
		h := &Hub{HostKey: "key", STUN: []string{imp.stun}}
		url := setup(t, h)
		a := startCustom(t, Settings{Server: url, Name: "Host", Create: true, HostKey: "key"}, 1, imp.cfgA, nil, nil)
		wait(t, a, online)
		b := startCustom(t, Settings{Server: url, Name: "Guest", Invite: a.view().Invite}, 2, imp.cfgB, nil, nil)
		wait(t, b, func(s Status) bool { return len(s.Players) == 2 && s.Players[0].Path == "Direct" && s.Players[0].Ping >= 0 })

		// Trigger signaling WebSocket drop 1.5s into a 10s continuous Zero Hour stream
		go func() {
			time.Sleep(1500 * time.Millisecond)
			h.mu.Lock()
			conn := h.rooms[mac(a.view().Invite, "room")].slots[2].live.c
			h.mu.Unlock()
			t.Logf("[SignalingBlip] Dropping Guest signaling WebSocket at t=1.5s while Direct P2P is healthy!")
			conn.CloseNow()
		}()

		sent, rx, maxGap, avgGap := measureStream(a, b, 1, 2, 10*time.Second, 40*time.Millisecond)
		stB := b.view()
		t.Logf("[SignalingBlip] State=%s | GameUDP: sent=%d rx=%d (%.1f%% delivered) MAX_FREEZE=%v avgGap=%v",
			stB.State, sent, rx, float64(rx)*100/float64(max(1, sent)), maxGap.Round(time.Millisecond), avgGap.Round(time.Millisecond))
	})

	// Scenario 4: Direct UDP 100% blackhole in Home Mode (Host Relay available) at ~185ms RTT
	t.Run("DirectUDPBlackhole_HomeModeFailover_185ms", func(t *testing.T) {
		imp := makeImpairedWAN(t, 92*time.Millisecond, 0)
		hHome := &Hub{HostKey: "key", Home: true, STUN: []string{imp.stun}}
		homeCert, err := identity()
		if err != nil {
			t.Fatal(err)
		}
		homeCtx, homeCancel := context.WithCancel(context.Background())
		t.Cleanup(homeCancel)
		homeLocal, err := serveLocal(homeCtx, hHome, &homeCert)
		if err != nil {
			t.Fatal(err)
		}
		homeCode := randomKey()
		homeAccess := mac(homeCode, "home-entry")
		homeOuter, err := serveLocal(homeCtx, entrance(homeAccess, homeLocal), nil)
		if err != nil {
			t.Fatal(err)
		}

		proxySrv := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, req *http.Request) {
			c, err := net.Dial("tcp4", homeOuter)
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
			clientConn, brw, err := hj.Hijack()
			if err != nil {
				return
			}
			defer clientConn.Close()
			go func() {
				buf := make([]byte, 32768)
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
			buf := make([]byte, 32768)
			for {
				n, e := c.Read(buf)
				if n > 0 {
					clientConn.Write(buf[:n])
				}
				if e != nil {
					return
				}
			}
		}))
		t.Cleanup(proxySrv.Close)
		proxyHTTP := proxySrv.Client()
		tr := proxyHTTP.Transport.(*http.Transport)
		tr.TLSClientConfig.InsecureSkipVerify = true
		baseDial := tr.DialContext
		tr.DialContext = func(ctx context.Context, network, addr string) (net.Conn, error) {
			return baseDial(ctx, "tcp4", strings.TrimPrefix(proxySrv.URL, "https://"))
		}

		homePin := pinOf(homeCert.Certificate[0])

		runDirectHome := func(id int, create bool, r homeRoute, cfgFn func(*webrtc.SettingEngine)) *station {
			ctx, cancel := context.WithCancel(context.Background())
			t.Cleanup(cancel)
			p := &station{w: &wire{make(chan []byte, 512), make(chan []byte, 512), make(chan struct{}), byte(id)}, stop: cancel, kick: make(chan int, 4)}
			c := Client{
				Settings:         Settings{Home: true, Name: fmt.Sprint("P", id), Create: create, Invite: homeCode, HostKey: "key"},
				Adapter:          p.w,
				route:            r,
				outerHTTP:        proxyHTTP,
				configureNetwork: cfgFn,
				Report:           func(s Status) { p.Lock(); p.s = s; p.Unlock() },
			}
			go func() {
				err := c.Run(ctx)
				if ctx.Err() == nil {
					c.Report(Status{State: "Error", Detail: err.Error()})
				}
			}()
			return p
		}

		hostSt := runDirectHome(1, true, homeRoute{public: "iran-test.trycloudflare.com", pin: homePin, access: homeAccess, local: homeLocal}, imp.cfgA)
		wait(t, hostSt, online)
		guestSt := runDirectHome(2, false, homeRoute{public: "iran-test.trycloudflare.com", pin: homePin, access: homeAccess}, imp.cfgB)
		wait(t, guestSt, func(s Status) bool { return len(s.Players) == 2 && s.Players[0].Path == "Direct" && s.Players[0].Ping >= 0 })

		t.Logf("[UDPBlackhole] Connected via Direct (ping=%dms). Triggering 100%% UDP blackhole at t=1.5s!", guestSt.view().Players[0].Ping)
		go func() {
			time.Sleep(1500 * time.Millisecond)
			_ = imp.lossA.SetLossRate(100, true)
			_ = imp.lossB.SetLossRate(100, true)
			t.Logf("[UDPBlackhole] Direct UDP set to 100%% loss at t=1.5s")
		}()

		sent, rx, maxGap, avgGap := measureStream(hostSt, guestSt, 1, 2, 16*time.Second, 40*time.Millisecond)
		var gPath string
		var gPing int
		for _, p := range hostSt.view().Players {
			if p.Slot == 2 {
				gPath, gPing = p.Path, p.Ping
			}
		}
		t.Logf("[UDPBlackhole] End Path=%s Ping=%dms | GameUDP: sent=%d rx=%d (%.1f%% delivered) MAX_FREEZE=%v avgGap=%v",
			gPath, gPing, sent, rx, float64(rx)*100/float64(max(1, sent)), maxGap.Round(time.Millisecond), avgGap.Round(time.Millisecond))

		// Now restore Direct UDP (0% loss) and verify seamless recovery back to Direct!
		_ = imp.lossA.SetLossRate(0, true)
		_ = imp.lossB.SetLossRate(0, true)
		t0Rec := time.Now()
		wait(t, hostSt, func(s Status) bool {
			for _, p := range s.Players {
				if p.Slot == 2 && p.Path == "Direct" {
					return true
				}
			}
			return false
		})
		t.Logf("[UDPBlackhole] Restored Direct UDP -> smoothly upgraded back to Direct in %v", time.Since(t0Rec).Round(time.Millisecond))
	})
}
