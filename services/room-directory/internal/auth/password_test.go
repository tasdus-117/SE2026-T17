package auth

import (
	"context"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestPasswordPolicy(t *testing.T) {
	for _, tc := range []struct {
		name, value string
		valid       bool
	}{
		{"14", strings.Repeat("x", 14), false}, {"15", strings.Repeat("x", 15), true},
		{"128", strings.Repeat("z", 128), true}, {"129", strings.Repeat("z", 129), false},
		{"unicode", strings.Repeat("ế", 15), true}, {"passphrase", "the quiet lake has blue stars", true},
		{"common", "password123456789", false}, {"common_case", "PASSWORD123456789", false},
		{"common_numeric", "123456789012345", false}, {"invalid_utf8", strings.Repeat("x", 15) + "\xff", false},
	} {
		t.Run(tc.name, func(t *testing.T) {
			if got := validPassword(tc.value); got != tc.valid {
				t.Fatalf("valid=%v want %v", got, tc.valid)
			}
		})
	}
}

func TestPasswordPHCAndSalt(t *testing.T) {
	c := testConfig()
	p, err := newPasswordEngine(c)
	if err != nil {
		t.Fatal(err)
	}
	a, err := p.hash(context.Background(), "a personal passphrase for testing")
	if err != nil {
		t.Fatal(err)
	}
	b, err := p.hash(context.Background(), "a personal passphrase for testing")
	if err != nil {
		t.Fatal(err)
	}
	if a == b || !strings.HasPrefix(a, "$argon2id$v=19$m=8192,t=1,p=1$") {
		t.Fatal("missing fresh salt / PHC profile")
	}
	if ok, err := p.verify(context.Background(), "a personal passphrase for testing", a); !ok || err != nil {
		t.Fatal(ok, err)
	}
	if ok, err := p.verify(context.Background(), "wrong password", a); ok || err != nil {
		t.Fatal(ok, err)
	}
	for _, bad := range []string{"", strings.Replace(a, "m=8192", "m=4294967295", 1), strings.Replace(a, "v=19", "v=16", 1)} {
		if _, err := p.verify(context.Background(), "irrelevant", bad); err == nil {
			t.Fatal("accepted invalid/unbounded PHC")
		}
	}
}

func TestConfigDefaultsAndBudgets(t *testing.T) {
	for _, name := range []string{"AUTH_DB_PATH", "AUTH_ARGON2_MEMORY_KIB", "AUTH_ARGON2_TIME", "AUTH_ARGON2_THREADS", "AUTH_MAX_HASH_CONCURRENCY", "AUTH_HASH_QUEUE_SIZE"} {
		t.Setenv(name, "")
	}
	c, err := LoadConfig()
	if err != nil || c != DefaultConfig() || !filepath.IsAbs(c.DBPath) {
		t.Fatal(c, err)
	}
	wd, err := os.Getwd()
	if err != nil {
		t.Fatal(err)
	}
	defer os.Chdir(wd)
	if err = os.Chdir(t.TempDir()); err != nil {
		t.Fatal(err)
	}
	other, err := LoadConfig()
	if err != nil || other.DBPath != c.DBPath {
		t.Fatal("default path varies by working directory", err)
	}
	if err = os.Mkdir("data", 0700); err != nil {
		t.Fatal(err)
	}
	if err = os.WriteFile(filepath.Join("data", "smallarena.db"), []byte("legacy"), 0600); err != nil {
		t.Fatal(err)
	}
	if _, err = LoadConfig(); err == nil {
		t.Fatal("legacy database was silently bypassed")
	}
	t.Setenv("AUTH_DB_PATH", filepath.Join(wd, "explicit.db"))
	if configured, err := LoadConfig(); err != nil || configured.DBPath != filepath.Join(wd, "explicit.db") {
		t.Fatal("explicit path rejected", err)
	}
	if err = os.Chdir(wd); err != nil {
		t.Fatal(err)
	}
	t.Setenv("AUTH_DB_PATH", "relative/auth.db")
	if _, err := LoadConfig(); err == nil {
		t.Fatal("relative database path accepted")
	}
	t.Setenv("AUTH_DB_PATH", "")
	t.Setenv("AUTH_MAX_HASH_CONCURRENCY", "0")
	if _, err := LoadConfig(); err == nil {
		t.Fatal("zero workers")
	}
	t.Setenv("AUTH_MAX_HASH_CONCURRENCY", "2")
	t.Setenv("AUTH_ARGON2_MEMORY_KIB", "999999999999")
	if _, err := LoadConfig(); err == nil {
		t.Fatal("unbounded memory")
	}
}

func BenchmarkArgon2id(b *testing.B) {
	p, err := newPasswordEngine(DefaultConfig())
	if err != nil {
		b.Fatal(err)
	}
	b.ReportAllocs()
	b.ResetTimer()
	for i := 0; i < b.N; i++ {
		if _, err := p.hash(context.Background(), "a unique benchmark passphrase only"); err != nil {
			b.Fatal(err)
		}
	}
}
