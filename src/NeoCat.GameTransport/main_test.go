package main

import (
	"bytes"
	"net"
	"net/http/httptest"
	"testing"
	"time"

	"github.com/tailscale/tailcat"
	"tailscale.com/tstest/integration"
)

func TestNativeGameDatagramsRoundTrip(t *testing.T) {
	dm := integration.RunDERPAndSTUN(t, func(string, ...any) {}, "127.0.0.1")
	echo, err := net.ListenUDP("udp4", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		t.Fatal(err)
	}
	defer echo.Close()
	go func() {
		b := make([]byte, 65536)
		for {
			n, peer, err := echo.ReadFromUDP(b)
			if err != nil {
				return
			}
			echo.WriteToUDP(b[:n], peer)
		}
	}()
	host := &gameTransport{targetPort: echo.LocalAddr().(*net.UDPAddr).Port, newServer: func() *tailcat.Server {
		return &tailcat.Server{Region: dm.Regions[1], PresharedKey: tailcat.NewPresharedKey(), Logf: func(string, ...any) {}}
	}}
	defer host.close()
	invitation, err := host.host()
	if err != nil {
		t.Fatal(err)
	}
	if !validInvite(invitation) {
		t.Fatal("invalid generated invitation")
	}
	client := &gameTransport{}
	defer client.close()
	port, err := client.join(invitation)
	if err != nil {
		t.Fatal(err)
	}
	game, err := net.DialUDP("udp4", nil, &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1), Port: port})
	if err != nil {
		t.Fatal(err)
	}
	defer game.Close()
	for _, size := range []int{4, 0, 17, 1200, tailcat.MaxUDPPayload} {
		want := bytes.Repeat([]byte{byte(size % 251)}, size)
		game.SetDeadline(time.Now().Add(10 * time.Second))
		if _, err := game.Write(want); err != nil {
			t.Fatal(err)
		}
		actual := make([]byte, 65536)
		n, err := game.Read(actual)
		if err != nil {
			t.Fatalf("UDP size %d: %v", size, err)
		}
		if !bytes.Equal(actual[:n], want) {
			t.Fatalf("datagram boundary/content changed for size %d", size)
		}
	}
	countsDeadline := time.Now().Add(time.Second)
	for (client.tx.Load() != 5 || client.rx.Load() != 5) && time.Now().Before(countsDeadline) {
		time.Sleep(time.Millisecond)
	}
	if client.tx.Load() != 5 || client.rx.Load() != 5 {
		t.Fatal("unexpected packet counts")
	}
	if _, err := game.Write(make([]byte, tailcat.MaxUDPPayload+1)); err != nil {
		t.Fatal(err)
	}
	deadline := time.Now().Add(time.Second)
	for client.dropped.Load() == 0 && time.Now().Before(deadline) {
		time.Sleep(time.Millisecond)
	}
	if client.dropped.Load() != 1 {
		t.Fatal("oversize native packet not reported")
	}
}

func TestControlBoundaryAndInviteValidation(t *testing.T) {
	g := &gameTransport{mode: "closed"}
	h := g.handler(28743)
	for _, origin := range []string{"https://example.com", "null"} {
		r := httptest.NewRequest("GET", "http://127.0.0.1:28743/status", nil)
		r.Header.Set("Origin", origin)
		w := httptest.NewRecorder()
		h.ServeHTTP(w, r)
		if w.Code != 403 {
			t.Fatal("browser controls accepted")
		}
	}
	r := httptest.NewRequest("GET", "http://localhost:28743/status", nil)
	w := httptest.NewRecorder()
	h.ServeHTTP(w, r)
	if w.Code != 403 {
		t.Fatal("unexpected Host accepted")
	}
	for _, s := range []string{"", "neocat1:tcfile:///x", "neocat1:tc\nsecret", "https://example.com"} {
		if validInvite(s) {
			t.Fatal("invalid invitation accepted")
		}
	}
}
