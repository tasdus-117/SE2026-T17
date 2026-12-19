package auth

import (
	"encoding/json"
	"errors"
	"io"
	"math"
	"net"
	"net/http"
	"strconv"
	"strings"
)

func reply(w http.ResponseWriter, status int, value any) {
	w.Header().Set("Cache-Control", "no-store")
	w.Header().Set("Content-Type", "application/json")
	w.WriteHeader(status)
	if value != nil {
		_ = json.NewEncoder(w).Encode(value)
	}
}
func fail(w http.ResponseWriter, err error) {
	status := 500
	code := "internal_error"
	switch {
	case errors.Is(err, ErrDisplayName):
		status = 400
		code = "invalid_display_name"
	case errors.Is(err, ErrInvalidInput):
		status = 400
		code = err.Error()
	case errors.Is(err, ErrConflict):
		status = 409
		code = err.Error()
	case errors.Is(err, ErrUnauthorized):
		status = 401
		code = "invalid_credentials"
	case errors.Is(err, ErrOverloaded):
		status = 503
		code = err.Error()
		w.Header().Set("Retry-After", "1")
	}
	reply(w, status, map[string]string{"error": code})
}
func decode(w http.ResponseWriter, r *http.Request, v any) bool {
	return decodeBody(w, r, v, false)
}
func decodeBody(w http.ResponseWriter, r *http.Request, v any, allowEmpty bool) bool {
	r.Body = http.MaxBytesReader(w, r.Body, 8192)
	defer r.Body.Close()
	d := json.NewDecoder(r.Body)
	d.DisallowUnknownFields()
	err := d.Decode(v)
	if allowEmpty && err == io.EOF {
		return true
	}
	if err != nil || d.Decode(new(any)) != io.EOF {
		fail(w, ErrInvalidInput)
		return false
	}
	return true
}
func bearer(r *http.Request) string {
	h := r.Header.Get("Authorization")
	if !strings.HasPrefix(h, "Bearer ") {
		return ""
	}
	return strings.TrimPrefix(h, "Bearer ")
}
func remoteIP(r *http.Request) string {
	host, _, err := net.SplitHostPort(r.RemoteAddr)
	if err != nil {
		host = r.RemoteAddr
	}
	if ip := net.ParseIP(host); ip != nil {
		return ip.String()
	}
	return "unknown"
}
func (s *Service) limited(w http.ResponseWriter, r *http.Request, username string, register bool) bool {
	// Forwarded headers are untrusted; deployment must explicitly configure any trusted proxy before using them.
	wait := s.throttle.allow(remoteIP(r), strings.ToLower(username), register, s.now())
	if wait <= 0 {
		return false
	}
	w.Header().Set("Retry-After", strconv.Itoa(max(1, int(math.Ceil(wait.Seconds())))))
	reply(w, 429, map[string]string{"error": "rate_limited"})
	return true
}
func (s *Service) Mount(m *http.ServeMux) {
	m.HandleFunc("GET /me/settings", s.settings)
	m.HandleFunc("PUT /me/settings", s.settings)
	m.HandleFunc("PUT /me/tutorial-completion", s.completeTutorial)
	m.HandleFunc("POST /v1/auth/lan-proof", s.lanProof)
	m.HandleFunc("POST /v1/auth/lan-consume", s.lanProof)
	m.HandleFunc("PATCH /v1/auth/display-name", func(w http.ResponseWriter, r *http.Request) {
		u, err := s.AuthenticateAccessToken(r.Context(), bearer(r))
		if err != nil {
			fail(w, err)
			return
		}
		if wait := s.throttle.allowProfile(remoteIP(r), u.ID, s.now()); wait > 0 {
			w.Header().Set("Retry-After", strconv.Itoa(max(1, int(math.Ceil(wait.Seconds())))))
			reply(w, 429, map[string]string{"error": "rate_limited"})
			return
		}
		var b struct {
			DisplayName string `json:"displayName"`
		}
		if !decode(w, r, &b) {
			return
		}
		u, err = s.UpdateDisplayName(r.Context(), bearer(r), b.DisplayName)
		if err != nil {
			fail(w, err)
			return
		}
		reply(w, 200, map[string]string{"userId": u.ID, "username": u.Username, "displayName": u.DisplayName})
	})
	m.HandleFunc("POST /v1/auth/register", func(w http.ResponseWriter, r *http.Request) {
		var b struct {
			Username    string `json:"username"`
			DisplayName string `json:"displayName"`
			Password    string `json:"password"`
		}
		if !decode(w, r, &b) || s.limited(w, r, b.Username, true) {
			return
		}
		u, err := s.Register(r.Context(), b.Username, b.DisplayName, b.Password)
		if err != nil {
			fail(w, err)
			return
		}
		reply(w, 201, u)
	})
	m.HandleFunc("POST /v1/auth/login", func(w http.ResponseWriter, r *http.Request) {
		var b struct {
			Username          string `json:"username"`
			Password          string `json:"password"`
			ClientFingerprint string `json:"clientFingerprint"`
		}
		if !decode(w, r, &b) || s.limited(w, r, b.Username, false) {
			return
		}
		if !usernamePattern.MatchString(b.Username) { // Invalid account syntax still follows the generic verification path.
			b.Username = ""
		}
		t, err := s.Login(r.Context(), b.Username, b.Password, b.ClientFingerprint)
		if err == nil || errors.Is(err, ErrUnauthorized) {
			s.throttle.result(remoteIP(r), strings.ToLower(b.Username), err != nil, s.now())
		}
		if err != nil {
			fail(w, err)
			return
		}
		reply(w, 200, t)
	})
	m.HandleFunc("POST /v1/auth/refresh", func(w http.ResponseWriter, r *http.Request) {
		var b struct {
			RefreshToken string `json:"refreshToken"`
		}
		if !decode(w, r, &b) {
			return
		}
		t, err := s.Refresh(r.Context(), b.RefreshToken)
		if err != nil {
			fail(w, err)
			return
		}
		reply(w, 200, t)
	})
	m.HandleFunc("POST /v1/auth/logout", func(w http.ResponseWriter, r *http.Request) {
		if !decodeBody(w, r, &struct{}{}, true) {
			return
		}
		if err := s.Logout(r.Context(), bearer(r)); err != nil {
			fail(w, err)
			return
		}
		reply(w, 204, nil)
	})
	m.HandleFunc("GET /v1/auth/me", func(w http.ResponseWriter, r *http.Request) {
		u, err := s.AuthenticateAccessToken(r.Context(), bearer(r))
		if err != nil {
			fail(w, err)
			return
		}
		reply(w, 200, u)
	})
}
