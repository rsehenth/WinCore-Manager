# Synopsis: Agrega exportações JSON do WinCore Benchmark em uma proposta de referências WCS-2.
#
# Entrada: um ou mais arquivos gerados pela exportação JSON do histórico (BenchmarkHistory.ExportJson),
# contendo execuções completas reais de cada máquina de referência (docs/BENCHMARK-CALIBRATION.md, seções 3 a 5).
# Regras: por máquina, mediana das execuções por métrica (descarte e contagem conforme o protocolo); dispersão
# IQR/mediana ≤ 10 % (CPU, memória, disco) e ≤ 15 % (GPU); entre máquinas, média geométrica das medianas.
# A ferramenta só agrega e verifica — não adota valores. A adoção da WCS-2 é um commit revisado com os dados anexados.
#
# Compatível com Windows PowerShell 5.1 e PowerShell 7+.
#
# Exemplo: ./New-Wcs2Reference.ps1 -Path entrada-a.json, entrada-b.json -Report proposta-wcs2.md
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string[]] $Path,
    [string] $Report,
    # tipos de execução aceitos: execuções completas ('full') ou de um componente (ex.: 'cpu' para recolhas só do processador)
    [string[]] $Tipos = @('full')
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

$Kernels = 'sha256', 'blake2b', 'zlib_c', 'zlib_d'
$DiskTests = [ordered]@{
    seq_q8_read   = @('seq_q8', 'read')
    seq_q8_write  = @('seq_q8', 'write')
    rnd_q32_read  = @('rnd_q32', 'read')
    rnd_q1_read   = @('rnd_q1', 'read')
    rnd_q1_write  = @('rnd_q1', 'write')
}
$Units = @{
    'cpu.single.sha256' = 'MB/s'; 'cpu.single.blake2b' = 'MB/s'; 'cpu.single.zlib_c' = 'MB/s'; 'cpu.single.zlib_d' = 'MB/s'
    'cpu.multi.sha256' = 'MB/s'; 'cpu.multi.blake2b' = 'MB/s'; 'cpu.multi.zlib_c' = 'MB/s'; 'cpu.multi.zlib_d' = 'MB/s'
    'memory.copy' = 'GB/s'; 'memory.read' = 'GB/s'; 'memory.write' = 'GB/s'; 'memory.latency' = 'ns'
    'disk.seq_q8_read' = 'MB/s'; 'disk.seq_q8_write' = 'MB/s'; 'disk.rnd_q32_read' = 'MB/s'; 'disk.rnd_q1_read' = 'MB/s'; 'disk.rnd_q1_write' = 'MB/s'
    'gpu.fill' = 'cenas/s'; 'gpu.geometry' = 'cenas/s'
}
$MetricIds = @($Units.Keys | Sort-Object)

function Get-Prop([object] $obj, [string] $name) {
    # propriedade ausente no JSON (bloco nulo não é gravado) vira $null em vez de erro
    if ($null -eq $obj) { return $null }
    $property = $obj.PSObject.Properties[$name]
    if ($null -eq $property) { return $null }
    return $property.Value
}

function Test-Finite([object] $value) {
    return ($null -ne $value) -and ($value -is [double] -or $value -is [int] -or $value -is [long] -or $value -is [single] -or $value -is [decimal]) `
        -and -not [double]::IsNaN([double]$value) -and -not [double]::IsInfinity([double]$value)
}

function Get-MetricValue([object] $run, [string] $id) {
    if ($id.StartsWith('cpu.')) {
        $parts = $id.Split('.')
        $part = Get-Prop (Get-Prop $run 'cpu') $parts[1]
        return Get-Prop $part $parts[2]
    }
    switch ($id) {
        'memory.copy' { return Get-Prop (Get-Prop $run 'memory') 'copy' }
        'memory.read' { return Get-Prop (Get-Prop $run 'memory') 'read' }
        'memory.write' { return Get-Prop (Get-Prop $run 'memory') 'write' }
        'memory.latency' { return Get-Prop (Get-Prop $run 'memory') 'latency' }
        'gpu.fill' {
            $gpu = Get-Prop $run 'gpu'
            if ((Get-Prop $gpu 'software')) { return $null }
            return Get-Prop $gpu 'fill'
        }
        'gpu.geometry' {
            $gpu = Get-Prop $run 'gpu'
            if ((Get-Prop $gpu 'software')) { return $null }
            return Get-Prop $gpu 'geometry'
        }
    }
    if ($id.StartsWith('disk.')) {
        $pair = $DiskTests[$id.Substring(5)]
        $test = Get-Prop (Get-Prop (Get-Prop $run 'disk') 'tests') $pair[0]
        return Get-Prop $test $pair[1]
    }
    throw "métrica desconhecida: $id"
}

function Get-Median([double[]] $values) {
    $sorted = @($values | Sort-Object)
    $count = $sorted.Count
    if ($count -eq 0) { return $null }
    if ($count % 2 -eq 1) { return [double]$sorted[(($count - 1) / 2)] }
    return ($sorted[$count / 2 - 1] + $sorted[$count / 2]) / 2
}

function Get-Quartile([double[]] $values, [double] $q) {
    $sorted = @($values | Sort-Object)
    $position = ($sorted.Count - 1) * $q
    $low = [math]::Floor($position)
    $high = [math]::Ceiling($position)
    if ($low -eq $high) { return [double]$sorted[$low] }
    return $sorted[$low] + ($sorted[$high] - $sorted[$low]) * ($position - $low)
}

function ConvertTo-Significant([double] $value) {
    # três algarismos significativos, como nas referências da WCS-1
    if ($value -le 0 -or -not (Test-Finite $value)) { return $value }
    $scale = [math]::Pow(10, [math]::Floor([math]::Log10($value)) - 2)
    return [math]::Round($value / $scale, [System.MidpointRounding]::AwayFromZero) * $scale
}

function ConvertTo-Invariant([double] $value) {
    return $value.ToString('0.###', [System.Globalization.CultureInfo]::InvariantCulture)
}

# ---------------------------------------------------------------- carga e filtragem das execuções
$runs = @()
foreach ($file in $Path) {
    $loaded = Get-Content $file -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($loaded -isnot [array]) { $loaded = @($loaded) }
    $runs += @($loaded)
}
$usable = @($runs | Where-Object { $_.kind -in $Tipos -and $_.outcome -in @('completed', 'partial') -and (Get-Prop $_ 'hardware') })
if ($usable.Count -eq 0) { throw 'Nenhuma execução completa utilizável nos arquivos informados.' }
$engines = @($usable | ForEach-Object { $_.engineVersion } | Sort-Object -Unique)
if ($engines.Count -gt 1) { Write-Warning "Versões de motor misturadas: $($engines -join ', ')." }
$methodologies = @($usable | ForEach-Object { $_.methodology } | Sort-Object -Unique)
if ($methodologies.Count -gt 1) { Write-Warning "Metodologias misturadas: $($methodologies -join ', ')." }

$machines = @($usable | Group-Object { "$((Get-Prop $_ 'hardware').cpu)|$((Get-Prop $_ 'hardware').ramBytes)|$((Get-Prop $_ 'hardware').gpu)" })
Write-Host "Execuções utilizáveis: $($usable.Count) em $($machines.Count) máquina(s)."

# ---------------------------------------------------------------- medianas por máquina e verificação de dispersão
$perMachine = [ordered]@{}
foreach ($machine in $machines) {
    $runsOfMachine = @($machine.Group)
    $hardware = Get-Prop $runsOfMachine[0] 'hardware'
    $profile = @{}
    foreach ($id in $MetricIds) {
        $values = @($runsOfMachine | ForEach-Object { Get-MetricValue $_ $id } | Where-Object { $_ -gt 0 -and (Test-Finite $_) })
        if ($values.Count -lt 3) { $profile[$id] = $null; continue }
        $median = Get-Median ([double[]]$values)
        $spread = [double]::PositiveInfinity
        if ($median -gt 0) {
            $quartiles = (Get-Quartile ([double[]]$values) 0.75) - (Get-Quartile ([double[]]$values) 0.25)
            $spread = $quartiles / $median
        }
        $limit = 0.10
        if ($id.StartsWith('gpu.')) { $limit = 0.15 }
        $profile[$id] = @{ Median = $median; Spread = $spread; Stable = ($spread -le $limit) }
    }
    $perMachine[$machine.Name] = @{ Label = "$($hardware.cpu) · $([math]::Round($hardware.ramBytes / 1GB)) GB"; Profile = $profile }
}

# ---------------------------------------------------------------- agregação geométrica entre máquinas
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add('# Proposta de referências WCS-2 (agregação automática)')
$lines.Add('')
$lines.Add("- Execuções: $($usable.Count) · máquinas: $($machines.Count) · motores: $($engines -join ', ') · metodologias: $($methodologies -join ', ')")
$lines.Add('- Fontes: ' + (($Path | ForEach-Object { "`"$_`"" }) -join ', '))
$lines.Add('')
$headers = foreach ($machine in $perMachine.Values) { $machine.Label }
$lines.Add('| Métrica | Unidade | ' + ($headers -join ' | ') + ' | Proposta | Dispersão por máquina |')
$lines.Add('| --- | --- | ' + (($perMachine.Keys | ForEach-Object { '---' }) -join ' | ') + ' | --- | --- |')

$proposal = [ordered]@{}
foreach ($id in $MetricIds) {
    $medians = @()
    $stable = $true
    foreach ($machine in $perMachine.Values) {
        $entry = $machine.Profile[$id]
        if ($null -eq $entry) { $stable = $false; continue }
        $medians += $entry.Median
        $stable = $stable -and $entry.Stable
    }
    $aggregate = $null
    if ($stable -and $medians.Count -gt 0) {
        $logs = foreach ($m in $medians) { [math]::Log($m) }
        $aggregate = ConvertTo-Significant ([math]::Exp((@($logs) | Measure-Object -Average).Average))
    }
    $proposal[$id] = $aggregate
    $columns = foreach ($machine in $perMachine.Values) {
        $entry = $machine.Profile[$id]
        if ($null -eq $entry) { '—' } else { ConvertTo-Invariant ([math]::Round($entry.Median, 2)) }
    }
    $spreads = foreach ($machine in $perMachine.Values) {
        $entry = $machine.Profile[$id]
        if ($null -eq $entry) { '—' } else {
            $text = '{0:P1}' -f $entry.Spread
            if (-not $entry.Stable) { $text += ' (alta)' }
            $text
        }
    }
    $proposed = if ($null -ne $aggregate) { ConvertTo-Invariant $aggregate } else { '—' }
    $lines.Add("| $id | $($Units[$id]) | $($columns -join ' | ') | $proposed | $($spreads -join ' / ') |")
}
$lines.Add('')
$lines.Add('Métricas com dispersão alta ou execuções insuficientes ficam sem proposta (—): coletar novamente antes de adotar.')
$unresolved = @($MetricIds | Where-Object { $null -eq $proposal[$_] })
if ($unresolved.Count -gt 0) { $lines.Add("- Sem proposta: $($unresolved -join ', ')") }
if ($unresolved.Count -gt 0) {
    Write-Warning 'Há métricas sem proposta viável; a WCS-2 não pode ser adotada nesta rodada (docs/BENCHMARK-CALIBRATION.md, seção 5).'
}

$lines.Add('')
$lines.Add('## Instância proposta para BenchmarkMethodology (revisar antes de adotar)')
$lines.Add('')
$lines.Add('```csharp')
$lines.Add('new BenchmarkReferenceSet(')
$lines.Add('    "WCS-2", CpuProvisional: false,')
foreach ($part in 'Single', 'Multi') {
    $entries = foreach ($kernel in $Kernels) {
        $value = $proposal["cpu.$($part.ToLower()).$kernel"]
        if ($null -eq $value) { $value = 0 }
        "[`"$kernel`"] = $(ConvertTo-Invariant $value)"
    }
    $lines.Add("    Cpu$($part): new Dictionary<string, double> { $($entries -join ', ') },")
}
$memoryValues = foreach ($id in 'memory.copy', 'memory.read', 'memory.write', 'memory.latency') {
    $value = $proposal[$id]
    if ($null -eq $value) { $value = 0 }
    ConvertTo-Invariant $value
}
$lines.Add('    MemoryCopy: ' + $memoryValues[0] + ', MemoryRead: ' + $memoryValues[1] + ', MemoryWrite: ' + $memoryValues[2] + ', MemoryLatency: ' + $memoryValues[3] + ',')
$diskEntries = foreach ($id in $DiskTests.Keys) {
    $value = $proposal["disk.$id"]
    if ($null -eq $value) { $value = 0 }
    "[`"$id`"] = $(ConvertTo-Invariant $value)"
}
$lines.Add('    Disk: new Dictionary<string, double>')
$lines.Add('    {')
$lines.Add('        ' + ($diskEntries -join ', ') + ',')
$lines.Add('    },')
$lines.Add('    GpuFill: ' + $(if ($null -ne $proposal['gpu.fill']) { ConvertTo-Invariant $proposal['gpu.fill'] } else { 0 }) + ', GpuGeometry: ' + $(if ($null -ne $proposal['gpu.geometry']) { ConvertTo-Invariant $proposal['gpu.geometry'] } else { 0 }))
$lines.Add(');')
$lines.Add('```')
$lines.Add('')
$lines.Add('Valores `0` no esqueleto acima indicam métricas sem dados suficientes — completar a coleta antes de qualquer adoção.')

if ($Report) {
    Set-Content -Path $Report -Value $lines -Encoding UTF8
    Write-Host "Proposta escrita em $Report"
} else {
    $lines | ForEach-Object { Write-Host $_ }
}
