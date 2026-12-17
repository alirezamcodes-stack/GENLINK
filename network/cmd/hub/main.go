package main

import (
	"log"
	"net/http"
	"os"
	"strings"
	"time"
	lan "warfynx"
)

func envBool(key string) bool {
	v := strings.ToLower(strings.TrimSpace(os.Getenv(key)))
	return v == "1" || v == "true" || v == "yes"
}

func main() {
	pub := envBool("PUBLIC_CREATE")
	relay := envBool("RELAY") || pub
	stun := strings.Fields(os.Getenv("STUN_URLS"))
	if len(stun) == 0 {
		stun = []string{
			"stun:stun.cloudflare.com:3478",
			"stun:stun.nextcloud.com:443",
			"stun:stun.l.google.com:19302",
		}
	}
	h := &lan.Hub{
		Home:              relay,
		AllowPublicCreate: pub,
		HostKey:           os.Getenv("HOST_KEY"),
		TurnSecret:        os.Getenv("TURN_SECRET"),
		STUN:              stun,
		TURN:              strings.Fields(os.Getenv("TURN_URLS")),
	}
	if (!pub && len(h.HostKey) < 20) || (len(h.TURN) > 0 && len(h.TurnSecret) < 32) {
		log.Fatal("Configure HOST_KEY (20+ chars) or PUBLIC_CREATE=1, and for TURN configure TURN_SECRET (32+ chars)")
	}
	addr := os.Getenv("LISTEN")
	if addr == "" {
		if port := strings.TrimSpace(os.Getenv("PORT")); port != "" {
			addr = ":" + port
		} else {
			addr = "127.0.0.1:8093"
		}
	}
	log.Printf("GENLINK hub listening on %s (public=%v relay=%v stun=%d turn=%d)", addr, pub, relay, len(h.STUN), len(h.TURN))
	srv := &http.Server{Addr: addr, Handler: h, ReadHeaderTimeout: 5 * time.Second, MaxHeaderBytes: 16384}
	log.Fatal(srv.ListenAndServe())
}
