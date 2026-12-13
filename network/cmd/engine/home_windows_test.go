package main

import (
	"bytes"
	"context"
	"io"
	"net"
	"os"
	"testing"
	"time"
	lan "warfynx"
)

type testGuest struct {
	done   chan struct{}
	frames chan []byte
}

func (g *testGuest) MAC() net.HardwareAddr                { return net.HardwareAddr{2, 11, 22, 33, 44, 55} }
func (g *testGuest) Configure(context.Context, int) error { return nil }
func (g *testGuest) Read([]byte) (int, error)             { <-g.done; return 0, io.EOF }
func (g *testGuest) Write(b []byte) (int, error)          { g.frames <- bytes.Clone(b); return len(b), nil }
func (g *testGuest) Close() error                         { close(g.done); return nil }

func TestHomeLive(t *testing.T) {
	if os.Getenv("WARFYNX_LIVE_HOME") != "1" {
		t.Skip("requires explicit live tunnel and TAP testing")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 115*time.Second)
	defer cancel()
	dev, err := openTap()
	if err != nil {
		t.Fatal(err)
	}
	reports := make(chan lan.Status, 128)
	fail := make(chan error, 2)
	host := lan.Client{Settings: lan.Settings{Name: "Host test", Home: true, Create: true, RelayOnly: true, Password: "local-test"}, Adapter: dev, Publish: publish, Report: func(s lan.Status) { reports <- s }}
	defer func() {
		cancel()
		select {
		case <-fail:
		case <-time.After(4 * time.Second):
		}
	}()
	go func() { fail <- host.Run(ctx) }()
	var guest *testGuest
	for {
		select {
		case <-ctx.Done():
			t.Fatal("timeout")
		case e := <-fail:
			t.Fatal(e)
		case s := <-reports:
			if s.State != "Online" {
				t.Log("state", s.State)
				continue
			}
			if guest == nil {
				t.Log("Host online, public pinned WSS verified, address", s.IP)
				guest = &testGuest{make(chan struct{}), make(chan []byte, 10)}
				other := lan.Client{Settings: lan.Settings{Name: "Guest test", Home: true, Invite: s.Invite, RelayOnly: true, Password: "local-test"}, Adapter: guest, Report: func(s lan.Status) { reports <- s }}
				go func() { fail <- other.Run(ctx) }()
			}
			if s.Slot == 2 && len(s.Players) == 2 && s.Players[0].Path == "Host relay" && s.Players[0].Ping >= 0 {
				t.Log("Authenticated guest joined through temporary address. Relay round trip ms", s.Players[0].Ping)
				u, e := net.ListenUDP("udp4", &net.UDPAddr{IP: lan.IP(1), Port: 8086})
				if e != nil {
					t.Fatal(e)
				}
				defer u.Close()
				b := []byte("Warfynx private UDP test")
				_, e = u.WriteToUDP(b, &net.UDPAddr{IP: net.IPv4bcast, Port: 8086})
				if e != nil {
					t.Fatal(e)
				}
				select {
				case frame := <-guest.frames:
					if !bytes.Contains(frame, b) {
						t.Fatal("unexpected data")
					}
					t.Log("Windows UDP 8086 broadcast arrived through home relay")
					return
				case <-time.After(5 * time.Second):
					t.Fatal("broadcast missing")
				}
			}
		}
	}
}
