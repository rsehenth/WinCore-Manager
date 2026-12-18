# LibreSpeed

This notice records the historical LibreSpeed engine developed in Stages 05E–06C. Stage 06D removed that engine from the distribution. Integration was postponed pending provider authorization and a sufficiently representative measurement methodology. Git history retains the implementation in commits `6c44306` and `b2a809e`.

Sources: [librespeed/speedtest-cli](https://github.com/librespeed/speedtest-cli), commit `8ff85efeb8e290101ac9e6959ad09ba03e15b8fe`, and [librespeed/speedtest](https://github.com/librespeed/speedtest), commit `172e15bf45c3fd00b20825c1f084c44701fd7aa0`. Both use LGPL-3.0. See `LibreSpeed-LICENSE.txt`.

WinCore Manager implemented the engine in C#. It adapted the protocol and measurement principles and did not incorporate upstream applications, Go or Node.js runtimes, interfaces or binaries.

| Reference | Former WinCore Manager implementation | Adaptation |
| --- | --- | --- |
| `speedtest-cli` (`speedtest.go`, `defs/server.go`) | `LibreSpeedEngine.cs`, `SpeedTestSupport.cs` | Public list at `https://librespeed.org/backend-servers/servers.php`, empty-response availability checks, latency-based server selection, whole 1 MiB downloads via `garbage.php?ckSize=`, uploads by `POST` to `empty.php`, and latency and jitter measurements. |
| `speedtest_worker.js`, `backend/garbage.php`, `backend/empty.php` | `SpeedTestSupport.cs` | Streaming without keeping response bodies in memory, per-test data cap, bandwidth percentile and concurrent loaded latency. The engine did not send LibreSpeed telemetry. |

The former engine used standard TLS validation, accepted HTTPS servers from the public list (HTTP on loopback for tests), limited the catalog size and the number of servers probed, and flagged results when it reached the data cap. Third parties and sponsors operate the public list and servers under their own terms and policies. The former engine consulted the list and tested only on explicit user action. After Stage 06D, Network Diagnostics does not consult the list. Its speed-test section opens `https://librespeed.org/` in the default browser on request, with no WinCore Manager telemetry.
