<#
.SYNOPSIS
    Opens the Playground model in Emulate3D 2026 (if it is not open yet) and
    turns on the built-in MCP server ("Web Server" switch, port 9080).

.DESCRIPTION
    The MCP server stops every time Emulate3D restarts. This script clicks the
    "Web Server" switch in the Emulate3D status bar through Windows UI
    Automation, so no mouse is needed. It then waits until port 9080 is open.

    Note: UI Automation's Toggle() only changes how the switch looks and does
    NOT start the server. The script uses Invoke() (a real click) instead.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\scripts\Start-Emulate3D-MCP.ps1
#>
param(
    [string]$Emulate3D = 'C:\Program Files (x86)\Emulate3D 2026\Demo3D.exe',
    # The project is saved in folder form: open the Model.demo3dx inside it,
    # not the Playground.demo3dx folder itself ("Access ... is denied").
    [string]$Model = (Join-Path $PSScriptRoot '..\Playground.demo3dx\Model.demo3dx'),
    [int]$Port = 9080,
    [int]$TimeoutSeconds = 180
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [Windows.Automation.AutomationElement]

function Test-McpPort {
    $null -ne (Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue)
}

if (Test-McpPort) { Write-Host "MCP server already listening on port $Port."; return }

# 1. Start Emulate3D with the model if it is not running.
# Prefer an instance with a main window: a leftover windowless Demo3D process
# (e.g. from a previous session) would otherwise be picked and never show the switch.
$proc = Get-Process Demo3D -ErrorAction SilentlyContinue |
    Sort-Object @{ Expression = { $_.MainWindowHandle -eq 0 }; Ascending = $true },
                @{ Expression = 'StartTime'; Descending = $true } |
    Select-Object -First 1
if (-not $proc) {
    $modelPath = (Resolve-Path $Model).Path
    Write-Host "Starting Emulate3D with $modelPath ..."
    $proc = Start-Process -FilePath $Emulate3D -ArgumentList "`"$modelPath`"" -PassThru
}

# 2. Wait for the main window and the "Web Server" switch (the model must finish loading).
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$switch = $null
while (-not $switch -and (Get-Date) -lt $deadline) {
    $win = $AE::RootElement.FindFirst([Windows.Automation.TreeScope]::Children,
        (New-Object Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $proc.Id)))
    if ($win -and $win.Current.Name -like '*Emulate3D*') {
        $switch = $win.FindFirst([Windows.Automation.TreeScope]::Descendants,
            (New-Object Windows.Automation.PropertyCondition($AE::NameProperty, 'Web Server')))
    }
    if (-not $switch) { Start-Sleep -Seconds 2 }
}
if (-not $switch) { throw "Could not find the 'Web Server' switch in Emulate3D within $TimeoutSeconds s." }

# 3. Click it (Invoke) if it is off.
$toggle = $switch.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
if ($toggle.Current.ToggleState -ne 'On') {
    $switch.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}

# 4. Wait for the port.
while (-not (Test-McpPort) -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 1 }
if (Test-McpPort) {
    Write-Host "MCP server is running: http://localhost:$Port/mcp"
} else {
    throw "The 'Web Server' switch is $($toggle.Current.ToggleState), but nothing is listening on port $Port."
}
