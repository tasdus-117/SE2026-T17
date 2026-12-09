package main

import (
	"context"
	"io"
	"net"
	"net/http"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"smallarena/room-directory/internal/auth"
	"smallarena/room-directory/internal/directory"
)

func TestCombinedRoutesAndGracefulShutdown(t *testing.T) {
	c := auth.DefaultConfig()
	c.Memory = 8192
	c.Time = 1
	c.Threads = 1
	store, err := auth.OpenStore(context.Background(), filepath.Join(t.TempDir(), "private", "auth.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer store.Close()
	service, err := auth.NewService(store, c)
	if err != nil {
		t.Fatal(err)
	}
	l, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	done := make(chan error, 1)
	go func() { done <- serve(ctx, l, directory.New("management-only", nil, 0, 0), service) }()
	client := http.Client{Timeout: time.Second}
	root := "http://" + l.Addr().String()
	for path, want := range map[string]int{"/healthz": 200, "/v1/rooms": 200, "/v1/auth/me": 401} {
		r, err := client.Get(root + path)
		if err != nil {
			t.Fatal(err)
		}
		io.Copy(io.Discard, r.Body)
		r.Body.Close()
		if r.StatusCode != want {
			t.Fatal(path, r.StatusCode)
		}
	}
	r, err := client.Post(root+"/v1/rooms/register", "application/json", strings.NewReader(`{}`))
	if err != nil {
		t.Fatal(err)
	}
	r.Body.Close()
	if r.StatusCode != 401 {
		t.Fatal("directory protection changed")
	}
	r, err = client.Post(root+"/v1/auth/register", "application/json", strings.NewReader(`{"username":"NewPlayer","displayName":"Player","password":"the maple forest has twelve moons"}`))
	if err != nil {
		t.Fatal(err)
	}
	r.Body.Close()
	if r.StatusCode != 201 {
		t.Fatal(r.StatusCode)
	}
	cancel()
	select {
	case err := <-done:
		if err != nil {
			t.Fatal(err)
		}
	case <-time.After(5 * time.Second):
		t.Fatal("HTTP/reaper/cleanup did not stop")
	}
}
