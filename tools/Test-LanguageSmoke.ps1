[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $PortableFolder,
    [Parameter(Mandatory)] [string] $Evidence,
    [string] $Python = 'python'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase

function Wait-Value([string] $Description, [scriptblock] $Value, [int] $Seconds = 30) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $Seconds) {
        try { $result = & $Value; if ($result) { return $result } }
        catch [System.Windows.Automation.ElementNotAvailableException] { }
        Start-Sleep -Milliseconds 180
    }
    throw "Timed out waiting for $Description"
}

function Find-Property($Scope, $Property, $Value) {
    if ($null -eq $Scope) { return $null }
    $condition = [System.Windows.Automation.PropertyCondition]::new($Property, $Value)
    return $Scope.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Find-Id($Scope, [string] $Id) {
    Find-Property $Scope ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) $Id
}

function Find-NamedControl($Scope, [string] $Name, $Type) {
    if ($null -eq $Scope) { return $null }
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $Name),
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $Type))
    return $Scope.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Get-Main([Diagnostics.Process] $Process) {
    $Process.Refresh()
    if ($Process.HasExited -or $Process.MainWindowHandle -eq [IntPtr]::Zero) { return $null }
    $element = [System.Windows.Automation.AutomationElement]::FromHandle($Process.MainWindowHandle)
    if (Find-Id $element 'SidebarToggle') { return $element }
    return $null
}

function Select-Navigation($Root, [string] $Label) {
    $item = Wait-Value "navigation item $Label" { Find-NamedControl $Root $Label ([System.Windows.Automation.ControlType]::RadioButton) }
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}

function Select-Language($Root, [string] $Label) {
    $combo = Wait-Value 'language selector' { Find-Id $Root 'LanguageSelector' }
    $expand = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($expand.Current.ExpandCollapseState -ne 'Expanded') { $expand.Expand() }
    $item = Wait-Value "language option $Label" { Find-NamedControl $combo $Label ([System.Windows.Automation.ControlType]::ListItem) }
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    if ($expand.Current.ExpandCollapseState -eq 'Expanded') { $expand.Collapse() }
}

function Get-CandidateProcess {
    Get-CimInstance -ClassName Win32_Process | Where-Object {
        $_.ExecutablePath -and $_.ExecutablePath.StartsWith($portable + '\', [StringComparison]::OrdinalIgnoreCase)
    }
}

function Assert-Clean([string] $Checkpoint) {
    if (@(Get-CandidateProcess).Count) { throw "Residual processes after $Checkpoint." }
    $database = Join-Path $portable 'Data/history.db'
    if (!(Test-Path -LiteralPath $database -PathType Leaf)) { throw 'Missing SQLite history.' }
    $query = "import pathlib,sqlite3,sys; db=sqlite3.connect(pathlib.Path(sys.argv[1]).as_uri()+'?mode=ro',uri=True); " +
        "print('integrity='+str(db.execute('PRAGMA integrity_check').fetchall())+' user_version='+str(db.execute('PRAGMA user_version').fetchone()[0])); db.close()"
    $result = & $Python -X utf8 -c $query $database
    if ($LASTEXITCODE -ne 0 -or $result -notmatch "^integrity=\[\('ok',\)\] user_version=1$") {
        throw "Invalid SQLite history: $result"
    }
    if (Test-Path -LiteralPath (Join-Path $portable 'Data/Diagnostics/unhandled-errors.log')) {
        throw 'Unexpected unhandled error log.'
    }
    Write-Output "$Checkpoint residualProcesses=0 SQLite $result"
}

$root = (Resolve-Path -LiteralPath $PortableFolder).Path
$portable = if (Test-Path -LiteralPath (Join-Path $root 'WinCoreManager.exe')) { $root } else { Join-Path $root 'WinCoreManager' }
$image = Join-Path $portable 'WinCoreManager.exe'
$settingsPath = Join-Path $portable 'settings.json'
$encoder = [Text.UTF8Encoding]::new($false)
$null = New-Item -ItemType Directory -Force -Path $Evidence

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
try {
    if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run the smoke without elevation.' }
} finally { $identity.Dispose() }

$labels = @{
    'pt-BR' = @{ Settings = 'Configurações'; History = 'Histórico'; Option = 'Português (Brasil)'; Next = 'en-US' }
    'en-US' = @{ Settings = 'Settings'; History = 'History'; Option = 'English (United States)'; Next = 'es-ES' }
    'es-ES' = @{ Settings = 'Configuración'; History = 'Historial'; Option = 'Español (internacional)'; Next = 'pt-BR' }
}

foreach ($language in @('pt-BR', 'en-US', 'es-ES')) {
    $current = $labels[$language]
    $target = $current.Next
    [IO.File]::WriteAllText($settingsPath,
        ('{"PortableMode":true,"Language":"' + $language + '","Theme":"Light","CheckUpdatesOnStartup":false,"AskBeforeClosing":false,"WelcomeBoardVersion":"999.0.0"}'),
        $encoder)
    $info = [Diagnostics.ProcessStartInfo]::new($image)
    $info.WorkingDirectory = $portable
    $info.UseShellExecute = $false
    $process = [Diagnostics.Process]::Start($info)
    try {
        $main = Wait-Value "main window in $language" { Get-Main $process } 45
        Select-Navigation $main $current.Settings
        $null = Wait-Value 'Settings page' { Find-Id $main 'LanguageSelector' }
        Select-Language $main $labels[$target].Option
        $null = Wait-Value "persisted language $target" {
            (Get-Content -Raw -Encoding UTF8 -LiteralPath $settingsPath | ConvertFrom-Json).Language -eq $target
        }
        $null = Wait-Value "navigation label in $target" {
            Find-NamedControl $main $labels[$target].Settings ([System.Windows.Automation.ControlType]::RadioButton)
        }
        Select-Navigation $main $labels[$target].History
        Start-Sleep -Milliseconds 800

        if (!$process.CloseMainWindow()) { throw 'WM_CLOSE did not reach the main window.' }
        if (!$process.WaitForExit(35000)) { throw "Clean exit timed out from $language." }
        if ($process.ExitCode -ne 0) { throw "Clean exit from $language returned $($process.ExitCode)." }
        Write-Output "$language -> $target navigation=ok persistence=ok exit=0"
        Assert-Clean "$language closed"
    }
    finally {
        if (!$process.HasExited) { $process.Kill() }
        $process.Dispose()
    }
}

Write-Output "Language smoke completed: pt-BR, en-US and es-ES."
