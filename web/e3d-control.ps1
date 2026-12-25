# Presses Emulate3D's own Start / Stop / Reset toolbar buttons through Windows UI Automation.
# Started by server.js: reads one command per line (state, start, stop, replay) and answers
# each with one line of JSON. "Stop" is only enabled while the model runs, so it tells us
# whether it is running.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [Windows.Automation.AutomationElement]
$buttons = @{}
$names = @{ start = 'Start'; stop = 'Stop'; reset = 'Reset' }

function Find-Buttons {
    $script:buttons = @{}
    $proc = Get-Process Demo3D -ErrorAction SilentlyContinue |
        Where-Object { $_.MainWindowHandle -ne 0 } |
        Sort-Object StartTime -Descending |
        Select-Object -First 1
    if (-not $proc) { throw 'Emulate3D is not open.' }
    $window = $AE::RootElement.FindFirst([Windows.Automation.TreeScope]::Children,
        (New-Object Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $proc.Id)))
    foreach ($key in $names.Keys) {
        $condition = New-Object Windows.Automation.AndCondition(
            (New-Object Windows.Automation.PropertyCondition($AE::NameProperty, $names[$key])),
            (New-Object Windows.Automation.PropertyCondition($AE::ClassNameProperty, 'LightweightBarItemLinkControl')))
        $button = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
        if (-not $button) { throw "Button '$($names[$key])' not found in Emulate3D." }
        $script:buttons[$key] = $button
    }
}

function Press-Button($name) {
    $button = $script:buttons[$name]
    if (-not $button.Current.IsEnabled) { throw "Emulate3D does not allow '$name' right now." }
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 400
}

function Invoke-Command3D($command) {
    if ($command -eq 'replay') {
        Press-Button 'reset'
        # Emulate3D answers before a reset is finished, and a Start in between can crash it.
        $deadline = (Get-Date).AddSeconds(8)
        while ($script:buttons['stop'].Current.IsEnabled -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300 }
        Start-Sleep -Seconds 3
        Press-Button 'start'
    } elseif ($command -ne 'state') {
        Press-Button $command
    }
    return $script:buttons['stop'].Current.IsEnabled
}

while ($null -ne ($line = [Console]::In.ReadLine())) {
    $command = $line.Trim()
    if ($command -notin 'state', 'start', 'stop', 'replay') { continue }
    try {
        # The buttons are looked up once; again if Emulate3D or the model was reopened.
        try {
            if ($buttons.Count -eq 0) { Find-Buttons }
            $null = $buttons['stop'].Current.IsEnabled
        } catch {
            Find-Buttons
        }
        $answer = @{ ok = $true; running = [bool](Invoke-Command3D $command) }
    } catch {
        $buttons = @{}
        $answer = @{ ok = $false; error = $_.Exception.Message }
    }
    [Console]::Out.WriteLine((ConvertTo-Json $answer -Compress))
    [Console]::Out.Flush()
}
