package lan

import (
	"bytes"
	"encoding/binary"
	"net"
	"time"
)

// Only allow frames between authenticated virtual endpoints. No bridge or L3 forwarding.
func Allowed(f []byte, src, dst Member, extraPort int) bool {
	return check(f, src, dst, extraPort, nil, false)
}

// Each flow map is private to one authenticated peer and only used on the mesh loop.
// Track both sides so unsolicited packets to local ephemeral ports cannot pass.
type flow struct {
	protocol      byte
	local, remote int
}
type flows map[flow]time.Time

func isGamePort(port int) bool {
	return port >= 8086 && port <= 8094
}

func check(f []byte, src, dst Member, extraPort int, table flows, outbound bool) bool {
	if len(f) < 42 || len(f) > 1514 || !bytes.Equal(f[6:12], src.Address()) {
		return false
	}
	target := dst.Address()
	unicast := bytes.Equal(f[:6], target)
	broadcast := bytes.Equal(f[:6], net.HardwareAddr{255, 255, 255, 255, 255, 255})
	u16 := binary.BigEndian.Uint16
	switch u16(f[12:14]) {
	case 0x0806:
		return (unicast || broadcast) && bytes.Equal(f[14:20], []byte{0, 1, 8, 0, 6, 4}) &&
			(u16(f[20:]) == 1 || u16(f[20:]) == 2 && unicast && bytes.Equal(f[32:38], target)) &&
			bytes.Equal(f[22:28], f[6:12]) && bytes.Equal(f[28:32], IP(src.Slot)) && bytes.Equal(f[38:42], IP(dst.Slot))
	case 0x0800:
		ip := f[14:]
		size := int(u16(ip[2:]))
		if ip[0] != 0x45 || size > len(ip) || size < 28 || u16(ip[6:])&0xbfff != 0 || !bytes.Equal(ip[12:16], IP(src.Slot)) {
			return false
		}
		d := ip[16:20]
		isUnicastDst := false
		if bytes.Equal(d, IP(dst.Slot)) {
			if !unicast {
				return false
			}
			isUnicastDst = true
		} else if bytes.Equal(d, IP(15)) || bytes.Equal(d, net.IPv4bcast.To4()) {
			if !broadcast || ip[9] != 17 {
				return false
			}
		} else if d[0] >= 224 && d[0] <= 239 && ip[9] == 17 {
			if !bytes.Equal(f[:6], []byte{1, 0, 94, d[1] & 127, d[2], d[3]}) {
				return false
			}
		} else {
			return false
		}
		switch ip[9] {
		case 1:
			// Allow ICMP Echo Request/Reply between authenticated virtual peers for diagnostics.
			return isUnicastDst && ip[21] == 0 && (ip[20] == 8 || ip[20] == 0)
		case 17:
			if int(u16(ip[24:])) != size-20 {
				return false
			}
		case 6:
			if size < 40 || ip[32]>>4 < 5 || int(ip[32]>>4)*4+20 > size {
				return false
			}
		default:
			return false
		}
		sport, dport := int(u16(ip[20:])), int(u16(ip[22:]))
		if ip[9] == 17 && isGamePort(sport) && isGamePort(dport) {
			return true
		}
		if sport < 1024 || dport < 1024 {
			return false
		}
		extraOK := extraPort >= 1024 && extraPort <= 65535
		if extraOK && sport == extraPort && dport == extraPort {
			return true
		}
		if table == nil {
			return false
		}
		key := flow{ip[9], sport, dport}
		if !outbound {
			key.local, key.remote = dport, sport
		}
		now := time.Now()
		if now.After(table[key]) {
			allowedDst := (ip[9] == 17 && isGamePort(dport)) || (extraOK && dport == extraPort)
			if !allowedDst || ip[9] == 6 && ip[33]&0x12 != 2 {
				return false
			}
			if len(table) >= 256 {
				for k, expiry := range table {
					if now.After(expiry) {
						delete(table, k)
					}
				}
				if len(table) >= 256 {
					return false
				}
			}
		}
		table[key] = now.Add(3 * time.Minute)
		return true
	}
	return false
}
