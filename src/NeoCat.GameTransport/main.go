// NeoCat's native-game UDP adapter. Only the fixed game port is served.
package main

import (
	"context"
	"errors"
	"flag"
	"fmt"
	"io"
	"net"
	"net/http"
	"os"
	"os/signal"
	"strconv"
	"strings"
	"sync"
	"sync/atomic"
	"syscall"
	"time"

	"github.com/tailscale/tailcat"
)

const gamePort = 27877

type gameTransport struct {
	mu              sync.Mutex
	server          *tailcat.Server
	client          *tailcat.Client
	packet          tailcat.ConnPacketConn
	local           *net.UDPConn
	cancel          context.CancelFunc
	invitation      string
	mode            string
	targetPort      int
	newServer       func() *tailcat.Server
	tx, rx, dropped atomic.Uint64
	peers           atomic.Int32
}

func validInvite(s string) bool {
	if !strings.HasPrefix(s, "neocat1:tc") || len(s) < 40 || len(s) > 2048 {
		return false
	}
	for _, c := range s[len("neocat1:"):] {
		if !(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_') {
			return false
		}
	}
	return true
}
func (g *gameTransport) closeLocked() {
	if g.cancel != nil {
		g.cancel()
		g.cancel = nil
	}
	if g.local != nil {
		g.local.Close()
		g.local = nil
	}
	if g.packet != nil {
		g.packet.Close()
		g.packet = nil
	}
	if g.client != nil {
		g.client.Close()
		g.client = nil
	}
	if g.server != nil {
		g.server.Close()
		g.server = nil
	}
	g.mode = "closed"
	g.invitation = ""
}
func (g *gameTransport) close() { g.mu.Lock(); defer g.mu.Unlock(); g.closeLocked() }
func (g *gameTransport) host() (string, error) {
	g.mu.Lock()
	defer g.mu.Unlock()
	if g.server != nil {
		return g.invitation, nil
	}
	if g.client != nil {
		return "", errors.New("already joined")
	}
	s := &tailcat.Server{PresharedKey: tailcat.NewPresharedKey(), Logf: func(string, ...any) {}}
	if g.newServer != nil {
		s = g.newServer()
	}
	s.OnUDP = func(port uint16) func(tailcat.ConnPacketConn) {
		if port != gamePort {
			return nil
		}
		return func(c tailcat.ConnPacketConn) {
			if g.peers.Add(1) > 3 {
				g.peers.Add(-1)
				c.Close()
				return
			}
			defer g.peers.Add(-1)
			defer c.Close()
			upstream, err := net.DialUDP("udp4", nil, &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1), Port: g.targetPort})
			if err != nil {
				return
			}
			defer upstream.Close()
			proxyPackets(c, upstream, &g.rx, &g.tx, &g.dropped)
		}
	}
	if err := s.Start(); err != nil {
		s.Close()
		return "", err
	}
	g.server = s
	g.mode = "host"
	g.invitation = "neocat1:" + string(s.TailcatAddr())
	return g.invitation, nil
}

type packetStream interface {
	Read([]byte) (int, error)
	Write([]byte) (int, error)
	Close() error
}

func proxyPackets(a, b packetStream, ab, ba, dropped *atomic.Uint64) {
	var once sync.Once
	closeBoth := func() { once.Do(func() { a.Close(); b.Close() }) }
	defer closeBoth()
	pump := func(dst, src packetStream, count *atomic.Uint64) {
		defer closeBoth()
		buffer := make([]byte, 65536)
		for {
			n, err := src.Read(buffer)
			if err != nil {
				return
			}
			if n > tailcat.MaxUDPPayload {
				dropped.Add(1)
				continue
			}
			if sent, err := dst.Write(buffer[:n]); err != nil || sent != n {
				return
			}
			count.Add(1)
		}
	}
	done := make(chan struct{})
	go func() { pump(a, b, ba); close(done) }()
	pump(b, a, ab)
	<-done
}
func (g *gameTransport) join(invitation string) (int, error) {
	if !validInvite(invitation) {
		return 0, errors.New("invalid invitation")
	}
	g.mu.Lock()
	defer g.mu.Unlock()
	if g.server != nil || g.client != nil {
		return 0, errors.New("transport already active")
	}
	ctx, cancel := context.WithCancel(context.Background())
	cl := tailcat.NewClient(tailcat.Addr(strings.TrimPrefix(invitation, "neocat1:")))
	cl.Logf = func(string, ...any) {}
	dialCtx, dialCancel := context.WithTimeout(ctx, 35*time.Second)
	packet, err := cl.DialUDPPort(dialCtx, gamePort)
	dialCancel()
	if err != nil {
		cancel()
		cl.Close()
		return 0, err
	}
	local, err := net.ListenUDP("udp4", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		cancel()
		packet.Close()
		cl.Close()
		return 0, err
	}
	g.client = cl
	g.packet = packet
	g.local = local
	g.cancel = cancel
	g.mode = "client"
	var endpointMu sync.Mutex
	var endpoint *net.UDPAddr
	go func() {
		buffer := make([]byte, 65536)
		for {
			n, source, err := local.ReadFromUDP(buffer)
			if err != nil {
				return
			}
			if n > tailcat.MaxUDPPayload {
				g.dropped.Add(1)
				continue
			}
			endpointMu.Lock()
			if endpoint == nil {
				endpoint = source
			}
			accepted := endpoint.String() == source.String()
			endpointMu.Unlock()
			if !accepted {
				continue
			}
			if sent, err := packet.Write(buffer[:n]); err != nil || sent != n {
				local.Close()
				return
			}
			g.tx.Add(1)
		}
	}()
	go func() {
		buffer := make([]byte, 65536)
		for {
			n, err := packet.Read(buffer)
			if err != nil {
				local.Close()
				return
			}
			endpointMu.Lock()
			destination := endpoint
			endpointMu.Unlock()
			if destination != nil {
				if _, err := local.WriteToUDP(buffer[:n], destination); err != nil {
					return
				}
				g.rx.Add(1)
			}
		}
	}()
	return local.LocalAddr().(*net.UDPAddr).Port, nil
}
func (g *gameTransport) handler(controlPort int) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.Host != net.JoinHostPort("127.0.0.1", strconv.Itoa(controlPort)) || r.Header.Get("Origin") != "" || r.Header.Get("Sec-Fetch-Site") != "" {
			http.Error(w, "forbidden", 403)
			return
		}
		switch {
		case r.URL.Path == "/host" && r.Method == "POST":
			invitation, err := g.host()
			if err != nil {
				http.Error(w, "host unavailable", 503)
				return
			}
			io.WriteString(w, invitation)
		case r.URL.Path == "/join" && r.Method == "POST":
			r.Body = http.MaxBytesReader(w, r.Body, 2048)
			body, err := io.ReadAll(r.Body)
			if err != nil || !validInvite(string(body)) {
				http.Error(w, "invalid invitation", 400)
				return
			}
			port, err := g.join(string(body))
			if err != nil {
				http.Error(w, "connection unavailable", 503)
				return
			}
			fmt.Fprint(w, port)
		case r.URL.Path == "/status" && r.Method == "GET":
			g.mu.Lock()
			mode := g.mode
			g.mu.Unlock()
			fmt.Fprintf(w, "%s|%d|%d|%d|%d", mode, g.tx.Load(), g.rx.Load(), g.dropped.Load(), g.peers.Load())
		case r.URL.Path == "/close" && r.Method == "POST":
			g.close()
			io.WriteString(w, "closed")
		default:
			http.NotFound(w, r)
		}
	})
}
func main() {
	controlPort := flag.Int("control-port", 28743, "loopback control port")
	flag.Parse()
	if *controlPort < 1024 || *controlPort > 65535 {
		os.Exit(2)
	}
	g := &gameTransport{targetPort: gamePort, mode: "closed"}
	defer g.close()
	server := &http.Server{Addr: net.JoinHostPort("127.0.0.1", strconv.Itoa(*controlPort)), Handler: g.handler(*controlPort), ReadHeaderTimeout: 5 * time.Second}
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()
	go func() { <-ctx.Done(); server.Close(); g.close() }()
	// Never write invitations or Tailcat keys to logs.
	if err := server.ListenAndServe(); err != nil && err != http.ErrServerClosed {
		os.Exit(1)
	}
}
