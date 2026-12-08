param([string]$Exe, [string]$HomeDir)
$ErrorActionPreference = 'Stop'
# End-to-end test of the launcher's own installer on this PC (case 1: fresh launcher installation).
# Installs by clicking the real INSTALL button, checks files/shortcuts/Apps entry, then uninstalls the way
# Windows' installed-apps list does and checks everything is gone. Refuses to run if the launcher is already installed.
# Usage: powershell -File tools/e2e_launcher_setup.ps1 -Exe <published DMTVR Launcher.exe> -HomeDir <test launcher home>
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type -Namespace W -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern System.IntPtr SendMessage(System.IntPtr h, uint m, System.IntPtr w, System.IntPtr l);'
$A = [System.Windows.Automation.AutomationElement]
function Find-Button($name, $timeout = 20) {
  $sw = [Diagnostics.Stopwatch]::StartNew()
  while ($sw.Elapsed.TotalSeconds -lt $timeout) {
    $c = New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $name)
    $b = $A::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c)
    if ($b) { return $b }
    Start-Sleep -Milliseconds 400
  }
  throw "button '$name' not found"
}
function Click($el) { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }

$dir = Join-Path $env:LOCALAPPDATA 'Programs\D.M.TVR Launcher'
$installed = Join-Path $dir 'DMTVR Launcher.exe'
$start = Join-Path ([Environment]::GetFolderPath('Programs')) 'D.M.TVR Launcher.lnk'
$desk = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'D.M.TVR Launcher.lnk'
$reg = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\DMTVR-Launcher'
if (Test-Path $installed) { throw "already installed at $installed - not touching it" }

$env:DMTVR_LAUNCHER_HOME = $HomeDir
$p = Start-Process -FilePath $Exe -PassThru
Click (Find-Button 'INSTALL')
$p.WaitForExit(20000) | Out-Null
Start-Sleep 3
$new = Get-Process | Where-Object { $_.Path -eq $installed }
"downloaded copy exited: $($p.HasExited)"
"installed exe: $(Test-Path $installed) size=$((Get-Item $installed).Length) (download $((Get-Item $Exe).Length))"
"installed copy running: $([bool]$new)"
"start menu shortcut: $(Test-Path $start)  desktop shortcut: $(Test-Path $desk)"
$sh = New-Object -ComObject WScript.Shell
"shortcut target: $($sh.CreateShortcut($start).TargetPath)"
$k = Get-ItemProperty $reg
"apps entry: $($k.DisplayName) $($k.DisplayVersion) by $($k.Publisher); uninstall = $($k.UninstallString)"
# the installed copy should NOT offer to install again
Start-Sleep 2
$c = New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, 'Just run it from here')
"install offer shown by installed copy: $([bool]$A::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c))"
$new | Stop-Process -Force
Start-Sleep 1

# Uninstall the way Windows' installed apps list does it (the confirmation is a classic message box: click OK by its window handle).
$u = Start-Process -FilePath $installed -ArgumentList '--uninstall' -PassThru
$ok = $null
for ($i = 0; $i -lt 50 -and -not $ok; $i++) {
  Start-Sleep -Milliseconds 300
  foreach ($w in $A::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
    if ($w.Current.ProcessId -eq $u.Id) { $ok = $w.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, 'OK'))) } } }
[W.U]::SendMessage([IntPtr]$ok.Current.NativeWindowHandle, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
$u.WaitForExit(15000) | Out-Null
Start-Sleep 5
"after uninstall: exe=$(Test-Path $installed) folder=$(Test-Path $dir) start=$(Test-Path $start) desktop=$(Test-Path $desk) apps entry=$(Test-Path $reg)"
"launcher settings kept: $(Test-Path (Join-Path $HomeDir 'Launcher\settings.json'))"
