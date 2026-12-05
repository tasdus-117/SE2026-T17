package main

import (
	"context"
	"log"
	"net"
	"net/http"
	"os"
	"os/signal"
	"smallarena/room-directory/internal/directory"
	"syscall"
	"time"
)

func main() {
	address := os.Getenv("ROOM_DIRECTORY_ADDR")
	if address == "" {
		address = ":8080"
	}
	if len(os.Args) > 1 && os.Args[1] == "healthcheck" {
		host, port, err := net.SplitHostPort(address)
		if err != nil {
			os.Exit(1)
		}
		if host == "" || host == "0.0.0.0" || host == "::" {
			host = "127.0.0.1"
		}
		client := &http.Client{Timeout: 2 * time.Second}
		r, e := client.Get("http://" + net.JoinHostPort(host, port) + "/healthz")
		if e != nil {
			os.Exit(1)
		}
		defer r.Body.Close()
		if r.StatusCode != 200 {
			os.Exit(1)
		}
		return
	}
	listener, err := net.Listen("tcp", address)
	if err != nil {
		log.Fatal(err)
	}
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()
	log.Printf("room directory listening on %s", listener.Addr())
	if err = directory.Serve(ctx, listener, directory.New(os.Getenv("ROOM_DIRECTORY_AUTH_TOKEN"), nil, 15*time.Second, 8*time.Second)); err != nil {
		log.Fatal(err)
	}
}
