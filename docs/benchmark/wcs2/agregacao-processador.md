# Proposta de referências WCS-2 (agregação automática)

- Execuções: 3 · máquinas: 1 · motores: 1.0.0 · metodologias: WCS-1
- Fontes: "C:\Users\sehen\AppData\Local\Temp\commandcode\D--Testes-Projects-WinCore-Manager\8f646c52-b675-44aa-8c94-ad92aab41386\scratchpad\wcs2-cpu3\cpu-1.json", "C:\Users\sehen\AppData\Local\Temp\commandcode\D--Testes-Projects-WinCore-Manager\8f646c52-b675-44aa-8c94-ad92aab41386\scratchpad\wcs2-cpu3\cpu-2.json", "C:\Users\sehen\AppData\Local\Temp\commandcode\D--Testes-Projects-WinCore-Manager\8f646c52-b675-44aa-8c94-ad92aab41386\scratchpad\wcs2-cpu3\cpu-3.json"

| Métrica | Unidade | 12th Gen Intel(R) Core(TM) i7-12700KF · 32 GB | Proposta | Dispersão por máquina |
| --- | --- | --- | --- | --- |
| cpu.multi.blake2b | MB/s | 2889.4 | 2890 | 0,6% |
| cpu.multi.sha256 | MB/s | 28846.1 | 28800 | 1,6% |
| cpu.multi.zlib_c | MB/s | 473.2 | 473 | 1,2% |
| cpu.multi.zlib_d | MB/s | 10184.8 | 10200 | 2,1% |
| cpu.single.blake2b | MB/s | 245.3 | 245 | 9,1% |
| cpu.single.sha256 | MB/s | 2162.8 | 2160 | 0,1% |
| cpu.single.zlib_c | MB/s | 34.4 | 34.4 | 1,2% |
| cpu.single.zlib_d | MB/s | 737 | 737 | 0,8% |
| disk.rnd_q1_read | MB/s | — | — | — |
| disk.rnd_q1_write | MB/s | — | — | — |
| disk.rnd_q32_read | MB/s | — | — | — |
| disk.seq_q8_read | MB/s | — | — | — |
| disk.seq_q8_write | MB/s | — | — | — |
| gpu.fill | cenas/s | — | — | — |
| gpu.geometry | cenas/s | — | — | — |
| memory.copy | GB/s | — | — | — |
| memory.latency | ns | — | — | — |
| memory.read | GB/s | — | — | — |
| memory.write | GB/s | — | — | — |

Métricas com dispersão alta ou execuções insuficientes ficam sem proposta (—): coletar novamente antes de adotar.
- Sem proposta: disk.rnd_q1_read, disk.rnd_q1_write, disk.rnd_q32_read, disk.seq_q8_read, disk.seq_q8_write, gpu.fill, gpu.geometry, memory.copy, memory.latency, memory.read, memory.write

## Instância proposta para BenchmarkMethodology (revisar antes de adotar)

```csharp
new BenchmarkReferenceSet(
    "WCS-2", CpuProvisional: false,
    CpuSingle: new Dictionary<string, double> { ["sha256"] = 2160, ["blake2b"] = 245, ["zlib_c"] = 34.4, ["zlib_d"] = 737 },
    CpuMulti: new Dictionary<string, double> { ["sha256"] = 28800, ["blake2b"] = 2890, ["zlib_c"] = 473, ["zlib_d"] = 10200 },
    MemoryCopy: 0, MemoryRead: 0, MemoryWrite: 0, MemoryLatency: 0,
    Disk: new Dictionary<string, double>
    {
        ["seq_q8_read"] = 0, ["seq_q8_write"] = 0, ["rnd_q32_read"] = 0, ["rnd_q1_read"] = 0, ["rnd_q1_write"] = 0,
    },
    GpuFill: 0, GpuGeometry: 0
);
```

Valores `0` no esqueleto acima indicam métricas sem dados suficientes — completar a coleta antes de qualquer adoção.
