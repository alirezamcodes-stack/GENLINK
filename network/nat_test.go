package lan

import (
	"github.com/pion/logging"
	"github.com/pion/transport/v5/vnet"
	"github.com/pion/turn/v5"
	"github.com/pion/webrtc/v4"
	"net"
	"testing"
)

// Only the IP topology is emulated. Both ICE agents, STUN/TURN allocations,
// DTLS, SCTP, the signaling hub and Ethernet filters are the actual implementations.
func TestNAT(t *testing.T) {
	for _, path := range []string{"Direct", "Relay"} {
		t.Run(path, func(t *testing.T) {
			must := func(err error) {
				t.Helper()
				if err != nil {
					t.Fatal(err)
				}
			}
			log := logging.NewDefaultLoggerFactory()
			wan, err := vnet.NewRouter(&vnet.RouterConfig{CIDR: "0.0.0.0/0", LoggerFactory: log})
			must(err)
			add := func(router *vnet.Router, addr string) *vnet.Net {
				nic, e := vnet.NewNet(&vnet.NetConfig{StaticIPs: []string{addr}})
				must(e)
				must(router.AddNet(nic))
				return nic
			}
			server := add(wan, "203.0.113.1")
			client := func(pub, private string) func(*webrtc.SettingEngine) {
				nat := &vnet.NATType{MappingBehavior: vnet.EndpointIndependent, FilteringBehavior: vnet.EndpointIndependent}
				if path == "Relay" {
					nat.MappingBehavior = vnet.EndpointAddrPortDependent
					nat.FilteringBehavior = vnet.EndpointAddrPortDependent
				}
				router, e := vnet.NewRouter(&vnet.RouterConfig{StaticIPs: []string{pub}, CIDR: private + "/24", NATType: nat, LoggerFactory: log})
				must(e)
				nic := add(router, private)
				must(wan.AddRouter(router))
				return func(se *webrtc.SettingEngine) { se.SetNet(nic); se.SetIncludeLoopbackCandidate(false) }
			}
			one, two := client("198.51.100.1", "192.168.10.2"), client("192.0.2.1", "192.168.20.2")
			must(wan.Start())
			t.Cleanup(func() { wan.Stop() })
			socket, err := server.ListenPacket("udp", "203.0.113.1:3478")
			must(err)
			secret := randomKey()
			srv, err := turn.NewServer(turn.ServerConfig{Realm: "test", AuthHandler: turn.LongTermTURNRESTAuthHandler(secret, nil),
				PacketConnConfigs: []turn.PacketConnConfig{{PacketConn: socket, RelayAddressGenerator: &turn.RelayAddressGeneratorStatic{RelayAddress: net.ParseIP("203.0.113.1"), Address: "0.0.0.0", Net: server}}}})
			must(err)
			t.Cleanup(func() { srv.Close() })
			url := setup(t, &Hub{HostKey: "key", TurnSecret: secret, STUN: []string{"stun:203.0.113.1:3478"}, TURN: []string{"turn:203.0.113.1:3478?transport=udp"}})
			a := start(t, url, 1, "", "", false, one)
			wait(t, a, online)
			b := start(t, url, 2, a.view().Invite, "", false, two)
			wait(t, b, func(s Status) bool { return len(s.Players) == 2 && s.Players[0].Path == path && s.Players[0].Ping >= 0 })
			f := udp(2, 15)
			b.w.out <- f
			receive(t, a, f)
		})
	}
}
