package main

import (
	"log"
	"net/http"
	"os"
	"strings"
	"time"
	lan "warfynx"
)

func main() {
	h := &lan.Hub{HostKey: os.Getenv("HOST_KEY"), TurnSecret: os.Getenv("TURN_SECRET"), STUN: strings.Fields(os.Getenv("STUN_URLS")), TURN: strings.Fields(os.Getenv("TURN_URLS"))}
	if len(h.HostKey) < 20 || (len(h.TURN) > 0 && len(h.TurnSecret) < 32) {
		log.Fatal("Configure HOST_KEY (20+ chars) and, for TURN, TURN_SECRET (32+ chars)")
	}
	addr := os.Getenv("LISTEN")
	if addr == "" {
		addr = "127.0.0.1:8093"
	}
	log.Print("GENLINK signaling on ", addr)
	srv := &http.Server{Addr: addr, Handler: h, ReadHeaderTimeout: 5 * time.Second, MaxHeaderBytes: 16384}
	log.Fatal(srv.ListenAndServe())
}
