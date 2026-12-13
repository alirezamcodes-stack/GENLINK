package main

import (
	"bytes"
	"context"
	"encoding/binary"
	"net"
	"os"
	"testing"
	"time"
	lan "warfynx"
)

func TestWindowsTAP(t *testing.T) {
	if os.Getenv("WARFYNX_TAP_TEST") != "1" {
		t.Skip("requires a dedicated test adapter")
	}
	for _, slot := range []int{1, 2} {
		func() {
			dev, err := openTap()
			if err != nil {
				t.Fatal(err)
			}
			defer dev.Close()
			if err = dev.Configure(context.Background(), slot); err != nil {
				t.Fatal(err)
			}
			t.Log("DHCP", lan.IP(slot), dev.MAC())
			local := lan.Member{Slot: slot, MAC: dev.MAC().String()}
			peer := lan.Member{Slot: 3, MAC: "02:12:34:56:78:9a"}
			socket, err := net.ListenUDP("udp4", &net.UDPAddr{IP: lan.IP(slot), Port: 8086})
			if err != nil {
				t.Fatal(err)
			}
			defer socket.Close()
			frames := make(chan []byte, 16)
			stop := make(chan struct{})
			defer close(stop)
			go func() {
				for {
					b := make([]byte, 1600)
					n, e := dev.Read(b)
					if e != nil {
						return
					}
					select {
					case frames <- b[:n]:
					case <-stop:
						return
					}
				}
			}()
			// Verify Write does not deadlock while Read is blocked idle on the TAP handle.
			time.Sleep(300 * time.Millisecond)
			dummy := make([]byte, 60)
			copy(dummy, dev.MAC())
			copy(dummy[6:], peer.Address())
			dummy[12] = 0x08
			dummy[13] = 0x00
			wrote := make(chan error, 1)
			go func() {
				for range 5 {
					if _, e := dev.Write(dummy); e != nil {
						wrote <- e
						return
					}
				}
				wrote <- nil
			}()
			select {
			case e := <-wrote:
				if e != nil {
					t.Fatal("concurrent TAP Write failed:", e)
				}
			case <-time.After(2 * time.Second):
				t.Fatal("TAP Write deadlocked while Read was pending")
			}
			for _, target := range []net.IP{net.IPv4bcast, lan.IP(3)} {
				payload := []byte("WFX-Test-Local")
				_, err = socket.WriteToUDP(payload, &net.UDPAddr{IP: target, Port: 8086})
				if err != nil {
					t.Fatal(err)
				}
				deadline := time.After(5 * time.Second)
			read:
				for {
					select {
					case <-deadline:
						t.Fatal("No frame for ", target)
					case f := <-frames:
						if !lan.Allowed(f, local, peer, 0) {
							continue
						}
						if f[13] == 6 {
							r := bytes.Clone(f)
							copy(r, dev.MAC())
							copy(r[6:], peer.Address())
							r[21] = 2
							copy(r[22:], peer.Address())
							copy(r[28:], lan.IP(3))
							copy(r[32:], dev.MAC())
							copy(r[38:], lan.IP(slot))
							if !lan.Allowed(r, peer, local, 0) {
								t.Fatal("ARP blocked")
							}
							if _, err = dev.Write(r); err != nil {
								t.Fatal(err)
							}
							continue
						}
						if !bytes.Contains(f, payload) {
							continue
						}
						t.Log("Captured Windows UDP Ethernet frame for", target)
						if target.Equal(lan.IP(3)) {
							r := bytes.Clone(f)
							copy(r, dev.MAC())
							copy(r[6:], peer.Address())
							copy(r[26:], lan.IP(3))
							copy(r[30:], lan.IP(slot))
							binary.BigEndian.PutUint16(r[40:], 0)
							if _, err = dev.Write(r); err != nil {
								t.Fatal(err)
							}
							socket.SetReadDeadline(time.Now().Add(4 * time.Second))
							b := make([]byte, 100)
							n, remote, err := socket.ReadFromUDP(b)
							for err == nil && remote.IP.Equal(lan.IP(slot)) {
								t.Log("Ignoring local broadcast echo", remote)
								n, remote, err = socket.ReadFromUDP(b)
							}
							if err != nil {
								t.Fatal(err)
							}
							if !bytes.Equal(b[:n], payload) || !remote.IP.Equal(lan.IP(3)) {
								t.Fatal("unexpected response")
							}
							t.Log("UDP returned through TAP from", remote)
						}
						break read
					}
				}
			}
		}()
		time.Sleep(time.Second)
	}
}
