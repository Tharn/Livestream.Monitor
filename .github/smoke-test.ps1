# Starts a copy of the built app with a new profile, records what it shows, and closes it.
param([Parameter(Mandatory)][string]$BuildDirectory)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing

# A copy keeps the files the app writes out of the build output.
$appDirectory = Join-Path ([IO.Path]::GetTempPath()) "smoke-$([guid]::NewGuid())"
Copy-Item $BuildDirectory $appDirectory -Recurse
$app = Start-Process (Join-Path $appDirectory 'Livestream.Monitor.WPF.exe') -PassThru
$null = $app.Handle # Keeps the exit code readable after the process ends.

try {
    Start-Sleep -Seconds 20
    if ($app.HasExited) { throw "The app exited with code $($app.ExitCode)." }

    $bounds = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bitmap.Save((Join-Path $PWD 'smoke-test.png'))

    $ownProcess = New-Object System.Windows.Automation.PropertyCondition `
        ([System.Windows.Automation.AutomationElement]::ProcessIdProperty), $app.Id
    $windows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $ownProcess)
    if ($windows.Count -eq 0) { throw 'The app shows no window.' }

    foreach ($window in $windows) {
        Write-Host "Window: $($window.Current.Name)"
        $window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) |
            ForEach-Object { $_.Current.Name } |
            Where-Object { $_ } |
            Select-Object -Unique |
            ForEach-Object { Write-Host "  $_" }
    }

    if (!$app.CloseMainWindow()) { throw 'The main window did not accept a close request.' }
    if (!$app.WaitForExit(15000)) { throw 'The app did not exit after its window was closed.' }
    if ($app.ExitCode -ne 0) { throw "The app exited with code $($app.ExitCode)." }

    Write-Host 'Files beside the app:'
    Get-ChildItem $appDirectory -File -Include *.json, *.bin -Recurse | ForEach-Object { Write-Host "  $($_.Name)" }
    Write-Host 'Files in local application data:'
    Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Livestream.Monitor') -File -ErrorAction Ignore |
        ForEach-Object { Write-Host "  $($_.Name)" }
}
finally {
    if (!$app.HasExited) { $app.Kill() }
}
