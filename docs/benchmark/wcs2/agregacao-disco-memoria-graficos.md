# Proposta de referências WCS-2 (agregação automática)

- Execuções: 6 · máquinas: 1 · motores: 1.0.0 · metodologias: WCS-1
- Fontes: "C:\Users\sehen\AppData\Local\Temp\commandcode\D--Testes-Projects-WinCore-Manager\8f646c52-b675-44aa-8c94-ad92aab41386\scratchpad\wcs2-final3\execucao-1.json", "C:\Users\sehen\AppData\Local\Temp\commandcode\D--Testes-Projects-WinCore-Manager\8f646c52-b675-44aa-8c94-ad92aab41386\scratchpad\wcs2-final4\execucao-1.json", "C:\Users\sehen\AppData\Local\Temp\commandcode\D--Testes-Projects-WinCore-Manager\8f646c52-b675-44aa-8c94-ad92aab41386\scratchpad\wcs2-final4\execucao-2.json", "C:\Users\sehen\AppData\Local\Temp\commandcode\D--Testes-Projects-WinCore-Manager\8f646c52-b675-44aa-8c94-ad92aab41386\scratchpad\parciais\parcial-1.json", "C:\Users\sehen\AppData\Local\Temp\commandcode\D--Testes-Projects-WinCore-Manager\8f646c52-b675-44aa-8c94-ad92aab41386\scratchpad\parciais\parcial-2.json", "C:\Users\sehen\AppData\Local\Temp\commandcode\D--Testes-Projects-WinCore-Manager\8f646c52-b675-44aa-8c94-ad92aab41386\scratchpad\parciais\parcial-3.json"

| Métrica | Unidade | 12th Gen Intel(R) Core(TM) i7-12700KF · 32 GB | Proposta | Dispersão por máquina |
| --- | --- | --- | --- | --- |
| cpu.multi.blake2b | MB/s | 2947 | 2950 | 2,9% |
| cpu.multi.sha256 | MB/s | 29401.5 | 29400 | 2,9% |
| cpu.multi.zlib_c | MB/s | 481.9 | 482 | 3,8% |
| cpu.multi.zlib_d | MB/s | 10574.55 | 10600 | 2,2% |
| cpu.single.blake2b | MB/s | 93.6 | 93.6 | 5,0% |
| cpu.single.sha256 | MB/s | 2175.05 | 2180 | 0,6% |
| cpu.single.zlib_c | MB/s | 34.85 | 34.8 | 6,0% |
| cpu.single.zlib_d | MB/s | 747.45 | 747 | 2,7% |
| disk.rnd_q1_read | MB/s | 46.3 | — | 23,4% (alta) |
| disk.rnd_q1_write | MB/s | 212.7 | — | 13,2% (alta) |
| disk.rnd_q32_read | MB/s | 784.1 | 784 | 8,1% |
| disk.seq_q8_read | MB/s | 6953.85 | 6950 | 0,6% |
| disk.seq_q8_write | MB/s | 5764.65 | 5760 | 3,1% |
| gpu.fill | cenas/s | 358.2 | 358 | 1,0% |
| gpu.geometry | cenas/s | 869.3 | 869 | 1,2% |
| memory.copy | GB/s | 18.64 | 18.6 | 2,8% |
| memory.latency | ns | 90.4 | — | 10,5% (alta) |
| memory.read | GB/s | 38.8 | 38.8 | 2,1% |
| memory.write | GB/s | 22.06 | 22.1 | 4,8% |

Métricas com dispersão alta ou execuções insuficientes ficam sem proposta (—): coletar novamente antes de adotar.
- Sem proposta: disk.rnd_q1_read, disk.rnd_q1_write, memory.latency

## Instância proposta para BenchmarkMethodology (revisar antes de adotar)

```csharp
new BenchmarkReferenceSet(
    "WCS-2", CpuProvisional: false,
    CpuSingle: new Dictionary<string, double> { ["sha256"] = 2180, ["blake2b"] = 93.6, ["zlib_c"] = 34.8, ["zlib_d"] = 747 },
    CpuMulti: new Dictionary<string, double> { ["sha256"] = 29400, ["blake2b"] = 2950, ["zlib_c"] = 482, ["zlib_d"] = 10600 },
    MemoryCopy: 18.6, MemoryRead: 38.8, MemoryWrite: 22.1, MemoryLatency: 0,
    Disk: new Dictionary<string, double>
    {
        ["seq_q8_read"] = 6950, ["seq_q8_write"] = 5760, ["rnd_q32_read"] = 784, ["rnd_q1_read"] = 0, ["rnd_q1_write"] = 0,
    },
    GpuFill: 358, GpuGeometry: 869
);
```

Valores `0` no esqueleto acima indicam métricas sem dados suficientes — completar a coleta antes de qualquer adoção.
