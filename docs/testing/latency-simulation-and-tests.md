# Latency Simulation & Automated Latency Test Suite

## 1. Scope & One-Way vs RTT Semantics

Small Arena provides two complementary, opt-in latency/impairment mechanisms aligned with the network matrix in [test-plan.md](test-plan.md) (`RTT 0 / 50 / 100 / 200 ms`, `jitter 0 / 20 ms`, `loss 0 / 1 / 5%`):

| Layer | Implementation | Impairment Scope | One-Way vs RTT Semantics |
| --- | --- | --- | --- |
| **In-process Mirror transport wrapper** | `SmallArena.Domain.NetworkImpairmentOptions` + `SmallArena.Networking.NetworkImpairmentTransport` wrapping `Mirror.LatencySimulation` | **Reliable channel:** latency + Perlin jitter (no packet drop).<br>**Unreliable channel** (e.g., `NetworkMovement.CmdSubmitMovement`): latency + jitter + packet loss + out-of-order scramble. | All CLI/env values are **one-way per send direction** (`ClientSend` and `ServerSend`). When active on both directions (PlayMode single-process tests or both standalone endpoints), **Symmetric RTT = 2 × One-Way**. |
| **External UDP datagram proxy** | `tools/latency/UdpImpairmentProxy.cs` + `Invoke-LatencyHarness.ps1` | **All raw UDP datagrams** (impairs both KCP reliable retransmissions/ACKs and unreliable packets) plus temporary partition blackout/recovery. | Proxy injects **one-way** delay/jitter/loss independently on client→server and server→client directions (**Symmetric RTT = 2 × One-Way**). |

- **Zero default overhead:** When no `--arena-sim-*` flags or `SMALLARENA_SIM_*` environment variables are provided (or all are `0`), `NetworkImpairmentOptions.IsEnabled` is `false`, `NetworkImpairmentTransport` is never attached, and `KcpTransport` runs untouched.
- **Protocol & architecture locks preserved:** `ReconnectProtocol.Version` remains `13`, all **7 assemblies** and their `.asmdef` reference lists remain unchanged, and `Assets/Mirror/` is untouched.

---

## 2. CLI Flag & Environment Variable Contract

CLI flags override environment variables. Values use invariant decimal culture (`0`–max, finite only; negative, `NaN`, `Infinity`, missing, or out-of-range values fail fast with `ArgumentException` / `ArgumentOutOfRangeException`).

| CLI Flag | Environment Variable | Semantics | Range | Default |
| --- | --- | --- | --- | --- |
| `--arena-sim-latency-ms <n>` | `SMALLARENA_SIM_LATENCY_MS` | One-way base send delay in milliseconds (symmetric RTT = `2 × n`). | `0..2000` | `0` |
| `--arena-sim-jitter-ms <n>` | `SMALLARENA_SIM_JITTER_MS` | One-way jitter amplitude in milliseconds (converted to `0..0.5` seconds for `Mirror.LatencySimulation.jitter`). | `0..500` | `0` |
| `--arena-sim-loss-pct <n>` | `SMALLARENA_SIM_LOSS_PCT` | Packet loss percentage (`unreliableLoss` in Mirror; all UDP datagrams in UDP proxy). | `0..50` | `0` |
| `--arena-sim-scramble-pct <n>` | `SMALLARENA_SIM_SCRAMBLE_PCT` | Out-of-order scramble/reorder percentage (`unreliableScramble` in Mirror; UDP datagram reorder in proxy). | `0..50` | `0` |

### Examples
```powershell
# Symmetric 100 ms RTT (50 ms one-way per direction), 20 ms jitter, 1% unreliable loss:
# Pass on both server and client processes (or once in single-process PlayMode tests):
SmallArena.exe --arena-sim-latency-ms 50 --arena-sim-jitter-ms 20 --arena-sim-loss-pct 1

# Environment override (overridden by explicit CLI flags):
$env:SMALLARENA_SIM_LATENCY_MS = '100'
$env:SMALLARENA_SIM_JITTER_MS  = '20'
$env:SMALLARENA_SIM_LOSS_PCT   = '5'
```

---

## 3. Local Reproduction Commands

### Static, Compilation & UDP Harness Self-Tests
```powershell
git diff --check
./tools/Verify-Scaffold.ps1 -SkipEditorCheck
./tools/Verify-Input.ps1 -SkipCompilation
./tools/Compile-UnityAssemblies.ps1
./tools/Compile-UnityAssemblies.ps1 -DedicatedServer
./tools/latency/Test-LatencyHarness.ps1
```

### UDP Proxy Matrix Probe (No Unity Required)
Runs live localhost UDP probes + partition-blackout recovery across all 4 matrix profiles and writes JSON + Markdown reports to gitignored `TestResults/Latency/<run-id>/`:
```powershell
./tools/latency/Invoke-LatencyHarness.ps1 -Mode ProxyProbe
```

### Standalone Multi-Process Harness (Requires Instrumented / Authenticated Build)
Routes standalone server + client processes through `UdpImpairmentProxy` (default `-ImpairmentLayer UdpProxy`) or Mirror CLI flags (`-ImpairmentLayer Mirror`). Because production `SmallArena.exe` strips legacy `--arena-server`/`--arena-client` roles at the account gate (`ArenaLaunchOptions.ReadProcessOptions`), `Standalone` mode **fails closed** (recording `Result = Failed` and `JoinTimeMs = null`) unless real client connection/admission log evidence AND (for `UdpProxy`) bidirectional UDP traffic (`C2S > 0` and `S2C > 0`) are observed within `-JoinTimeoutSeconds`:
```powershell
# Instrumented fixture build:
./tools/latency/Invoke-LatencyHarness.ps1 -Mode Standalone -Player Builds/WindowsStandalone/SmallArena.exe

# Dedicated server + directory flow:
./tools/latency/Invoke-LatencyHarness.ps1 -Mode Standalone -Player Builds/WindowsStandalone/SmallArena.exe -DirectoryUrl http://127.0.0.1:18080 -DirectoryToken <token>
```

### Native Unity EditMode & PlayMode Suites (Unity `6000.6.8f1`)
```powershell
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe'
$root  = (Get-Location).Path
Start-Process $unity -Wait -NoNewWindow -ArgumentList @('-batchmode','-nographics','-projectPath',$root,'-runTests','-testPlatform','EditMode','-testResults',"$root\TestResults\CI\editmode-results.xml",'-logFile',"$root\Logs\editmode-tests.log")
Start-Process $unity -Wait -NoNewWindow -ArgumentList @('-batchmode','-nographics','-projectPath',$root,'-runTests','-testPlatform','PlayMode','-testResults',"$root\TestResults\CI\playmode-results.xml",'-logFile',"$root\Logs\playmode-tests.log")
./tools/Assert-UnityTestResults.ps1 -ResultsRoot TestResults/CI -TestPlatform editmode,playmode -InventoryPath tools/unity-test-inventory.json -RequireExactInventory
```

---

## 4. Measured Local Verification Evidence

Executed on Windows x64 with Unity `6000.6.8f1` on branch `feat/latency-simulation-and-tests` (base `origin/main@7816362`, `ReconnectProtocol.Version = 13`):

### Automated Suites
- **Unity EditMode (`NetworkImpairmentOptionsTests` + full suite):** `605/605` passed, `0` failed, `0` skipped (exact inventory match).
- **Unity PlayMode (`NetworkLatencySimulationTests` + `NetworkLatencyReconnectTests` + full suite):** `965/965` project tests passed (`967` total passed, `2` vendor skipped, `0` project skipped, `0` failed, exact inventory match).
  - Movement & reconciliation verified across `0 / 50 / 100 / 200 ms` symmetric RTT (`0 / 25 / 50 / 100 ms` one-way), `0 / 20 ms` jitter, `0 / 1 / 5%` unreliable loss (`1.40s`–`2.12s` per profile).
  - Authoritative hit validation (hit, cooldown rejection, wall occlusion, single-lethal credit, respawn, and `ShotRequestGate` expiry) verified across `0 / 100 / 200 ms` symmetric RTT (`1.87s`–`3.13s` per profile).
  - Retained reconnect (baseline snapshot, input/shot lock until `MatchBaselineAckMessage` + `ReconnectCommitMessage`, held-key release requirement, resumed control) verified at `100 ms` and `200 ms` symmetric RTT (`2.69s`–`3.31s`), plus grace-window expiry rejection (`GraceExpired`) at `200 ms` RTT (`2.74s`).
- **UDP Harness Self-Tests (`./tools/latency/Test-LatencyHarness.ps1`):** `23/23` passed, `0` failed (including FIFO burst ordering at `50 ms / jitter=0 / reorder=0`, concurrent `Dispose()` under active multi-client UDP traffic, and `Standalone` fail-closed verification against an idle dummy executable).

### Live Localhost UDP ProxyProbe Matrix (`Run ID: 20261225-192928-4e04cc82`)

| Profile | One-Way (ms) | Symmetric RTT (ms) | Jitter (ms) | Loss (%) | Join Probe (ms) | Observed RTT Avg / P95 (ms) | Probes Received | Reconnect (Post-Partition) | Cleanup | Result |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- | --- | --- |
| `Baseline_0ms` | 0 | 0 | 0 | 0 | 34.39 | 0.14 / 0.59 | 20/20 | Recovered | PortReleased | Passed |
| `Low_50ms` | 25 | 50 | 0 | 0 | 66.28 | 61.86 / 62.64 | 20/20 | Recovered | PortReleased | Passed |
| `Medium_100ms_J20_L1` | 50 | 100 | 20 | 1 | 135.75 | 137.92 / 154.50 | 20/20 | Recovered | PortReleased | Passed |
| `High_200ms_J20_L5` | 100 | 200 | 20 | 5 | 242.34 | 232.38 / 248.93 | 17/20 | Recovered | PortReleased | Passed |

### Not Executed in This Pass
- **`Invoke-LatencyHarness.ps1 -Mode Standalone`** against a freshly built `SmallArena.exe` Windows Standalone binary (no standalone player build was executed in this pass).
- **WAN / VPS multi-host acceptance testing** (requires real remote hosts/dedicated server deployment).
