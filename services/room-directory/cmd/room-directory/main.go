package main

import (
	"context"
	"log"
	"net"
	"net/http"
	"os"
	"os/signal"
	"smallarena/room-directory/internal/auth"
	"smallarena/room-directory/internal/directory"
	"smallarena/room-directory/internal/httpapi"
	"sync"
	"syscall"
	"time"
)

func main() {
	address := os.Getenv("ROOM_DIRECTORY_ADDR")
	if address == "" {
		address = "127.0.0.1:8080"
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
	if err := run(address); err != nil {
		log.Print(err)
		os.Exit(1)
	}
}

func run(address string) error {
	transport, err := httpapi.LoadConfig(address, os.Getenv)
	if err != nil {
		return err
	}
	config, err := auth.LoadConfig()
	if err != nil {
		return err
	}
	store, err := auth.OpenStore(context.Background(), config.DBPath)
	if err != nil {
		return err
	}
	defer store.Close()
	log.Printf("auth database opened: %s", store.Path())
	service, err := auth.NewService(store, config)
	if err != nil {
		return err
	}
	listener, err := net.Listen("tcp", address)
	if err != nil {
		return err
	}
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()
	log.Printf("room directory listening on %s", listener.Addr())
	return serve(ctx, listener, directory.New(os.Getenv("ROOM_DIRECTORY_AUTH_TOKEN"), nil, 15*time.Second, 8*time.Second), service, transport)
}

func serve(ctx context.Context, listener net.Listener, registry *directory.Registry, service *auth.Service, transport httpapi.Config) error {
	ctx, cancel := context.WithCancel(ctx)
	defer cancel()
	mux := http.NewServeMux()
	service.Mount(mux)
	registry.SetUserAuthenticator(service)
	mux.Handle("/", registry.Handler())
	server := &http.Server{Handler: transport.Wrap(mux), ReadHeaderTimeout: 2 * time.Second, ReadTimeout: 5 * time.Second,
		WriteTimeout: 12 * time.Second, IdleTimeout: 30 * time.Second, MaxHeaderBytes: 8192}
	var workers sync.WaitGroup
	workers.Add(3)
	go func() { defer workers.Done(); registry.Run(ctx, 2*time.Second) }()
	go func() { defer workers.Done(); service.RunCleanup(ctx) }()
	go func() {
		defer workers.Done()
		<-ctx.Done()
		deadline, done := context.WithTimeout(context.Background(), 3*time.Second)
		defer done()
		if server.Shutdown(deadline) != nil {
			_ = server.Close()
		}
	}()
	err := server.Serve(listener)
	cancel()
	workers.Wait()
	if err == http.ErrServerClosed {
		return nil
	}
	return err
}
