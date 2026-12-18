param(
  [string]$App=(Join-Path $PSScriptRoot '../../AiPulse.exe'),
  [string]$DataDir=(Join-Path $env:LOCALAPPDATA 'AI Pulse'),
  [string]$OllamaExecutable=(Join-Path $env:LOCALAPPDATA 'Programs/Ollama/ollama.exe'),
  [switch]$RestartOllama,
  [switch]$Disable,
  # Re-applies an existing capture setup after an Ollama update restored its own startup entry or the relay stopped.
  [switch]$Repair
)
$ErrorActionPreference='Stop'
$taskName='AIPULSE Usage Relay Watchdog'
function Register-RelayWatchdog([string]$Command,[string]$Arguments){
  # Per-user time trigger (no administrator rights). A relay that is already running makes the
  # repeated launch exit immediately, so this only restarts capture after a crash or port loss.
  $action=New-ScheduledTaskAction -Execute $Command -Argument $Arguments
  $trigger=New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 5)
  $settings=New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable
  Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings -Description 'Restarts the AI Pulse usage relay if it stopped, so Ollama capture recovers without a sign-in.' -Force | Out-Null
}
function Start-RelayAndWait([string]$Command,[string]$Arguments,$Config){
  Start-Process -FilePath $Command -ArgumentList $Arguments -WindowStyle Hidden
  $hosts=@('127.0.0.1')
  if([Net.Sockets.Socket]::OSSupportsIPv6){$hosts+='[::1]'}
  $deadline=[DateTime]::UtcNow.AddSeconds(15)
  do{
    $ready=@()
    foreach($address in $hosts){
      $base='http://'+$address+':'+$Config.ListenPort
      try{
        $health=Invoke-RestMethod ($base+'/health') -TimeoutSec 2
        if($health.service -ne 'AI Pulse observation gateway' -or !$health.relay){continue}
        $runtime=Invoke-RestMethod ($base+'/aipulse/runtime') -Headers @{'X-AIPULSE-Read-Key'=$Config.ReadKey} -TimeoutSec 2
        if($runtime.ready -and $runtime.relay -eq $health.relay -and $runtime.store -eq $health.store -and
           $runtime.backend -eq ('http://127.0.0.1:'+$Config.BackendPort)){$ready+=($runtime.relay+'/'+$runtime.store)}
      }catch{}
    }
    if($ready.Count -eq $hosts.Count -and @($ready | Select-Object -Unique).Count -eq 1){return 'Full'}
    Start-Sleep -Milliseconds 500
  }while([DateTime]::UtcNow -lt $deadline)
  if($ready.Count -gt 0){return 'Partial'}
  return 'Unavailable'
}
function Stop-VerifiedProcess($Record){
  # Check the snapshot again so a reused PID cannot stop an unrelated process.
  $current=Get-CimInstance Win32_Process -Filter ('ProcessId='+$Record.ProcessId)
  if($current -and $current.CreationDate -eq $Record.CreationDate -and $current.ExecutablePath -eq $Record.ExecutablePath){
    Stop-Process -Id $current.ProcessId -ErrorAction SilentlyContinue
  }
}
$App=(Resolve-Path -LiteralPath $App).Path
$DataDir=[IO.Path]::GetFullPath($DataDir)
$configFile=Join-Path $DataDir 'usage-relay.json'
$rollbackFile=Join-Path $DataDir 'relay/setup-rollback.json'
$runPath='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$startupLink=Join-Path ([Environment]::GetFolderPath('Startup')) 'Ollama.lnk'
$savedStartupLink=Join-Path $DataDir 'relay/Ollama-startup.lnk'
if($Disable -and $Repair){throw 'Choose either -Disable or -Repair.'}
$arguments='--usage-relay --data-dir "'+$DataDir+'"'
if($Repair -and !$RestartOllama){
  if(!(Test-Path -LiteralPath $configFile)){throw 'Capture is not configured. Run this script without -Repair to enable it.'}
  $config=Get-Content -LiteralPath $configFile -Raw | ConvertFrom-Json
  Set-ItemProperty -LiteralPath $runPath -Name 'AIPULSE Usage Relay' -Value ('"'+$App+'" '+$arguments)
  Register-RelayWatchdog $App $arguments
  $coverage=Start-RelayAndWait $App $arguments $config
  if($coverage -eq 'Full'){Write-Host 'Capture is ready on every supported loopback address.'}
  else{Write-Warning "Current coverage: $coverage. Check the failed route in AI Pulse. To migrate a running Ollama listener, first finish its jobs and run -Repair -RestartOllama."}
  return
}
if(!$RestartOllama){throw 'Re-run with -RestartOllama after your Ollama jobs finish and you quit AI Pulse.'}
if(!$Repair -and (Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'AiPulse.exe' -and $_.ExecutablePath -eq $App -and $_.CommandLine -notmatch '--usage-relay' })){throw 'Quit AIPULSE with Ctrl+Q before changing its capture configuration.'}
$OllamaExecutable=(Resolve-Path -LiteralPath $OllamaExecutable).Path
$ollamaFolder=Split-Path -Parent $OllamaExecutable
$config=$null
if($Disable){
  if(!(Test-Path -LiteralPath $rollbackFile)){throw 'No setup rollback file exists; no settings changed.'}
  $rollback=Get-Content -LiteralPath $rollbackFile -Raw | ConvertFrom-Json
  if(Test-Path -LiteralPath $configFile){$config=Get-Content -LiteralPath $configFile -Raw | ConvertFrom-Json}
}elseif($Repair){
  if(!(Test-Path -LiteralPath $configFile)){throw 'Capture is not configured; run this script without -Repair to enable it.'}
  $config=Get-Content -LiteralPath $configFile -Raw | ConvertFrom-Json
}else{
  if(Test-Path -LiteralPath $configFile){throw 'Capture is already configured. Disable it before changing ports.'}
  foreach($port in 11436){if(Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue){throw "Private backend port $port is occupied; no changes made."}}
  New-Item -ItemType Directory -Path (Join-Path $DataDir 'relay') -Force | Out-Null
  $run=Get-ItemProperty -LiteralPath $runPath
  $rollback=[pscustomobject]@{OllamaRun=$run.Ollama;OllamaExecutable=$OllamaExecutable;StartupLink=(Test-Path -LiteralPath $startupLink);CreatedUtc=[DateTime]::UtcNow.ToString('O')}
  $rollback | ConvertTo-Json | Set-Content -LiteralPath $rollbackFile -Encoding UTF8
  $keyBytes=New-Object byte[] 32
  $rng=[Security.Cryptography.RandomNumberGenerator]::Create();$rng.GetBytes($keyBytes);$rng.Dispose()
  $config=[ordered]@{ListenPort=11434;BackendPort=11436;LaunchBackend=$true;OllamaExecutable=$OllamaExecutable;ReadKey=([BitConverter]::ToString($keyBytes)).Replace('-','')}
}
# Explicit idle migration. Resolve listener owners before stopping anything.
$processes=Get-CimInstance Win32_Process
$relay=$processes | Where-Object {
  $_.ExecutablePath -eq $App -and $_.CommandLine -match '--usage-relay' -and
  $_.CommandLine.IndexOf(('--data-dir "'+$DataDir+'"'),[StringComparison]::OrdinalIgnoreCase) -ge 0
}
$ports=@()
if($config){
  if(!$Disable){$ports+=$config.ListenPort}
  $ports+=$config.BackendPort
}
$owners=foreach($port in $ports){
  Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue |
    Where-Object { $_.LocalAddress -in @('127.0.0.1','::1','0.0.0.0','::') } |
    Select-Object -ExpandProperty OwningProcess
}
$servers=$processes | Where-Object { $_.ProcessId -in $owners -and $_.ExecutablePath -eq $OllamaExecutable }
$trayPath=Join-Path $ollamaFolder 'ollama app.exe'
$tray=$processes | Where-Object { $_.ProcessId -in $servers.ParentProcessId -and $_.ExecutablePath -eq $trayPath }
foreach($process in @($tray)+@($relay)+@($servers)){if($process){Stop-VerifiedProcess $process}}
Start-Sleep -Seconds 2
if($Repair){
  # Ollama updates can restore its startup entries; park them again so the relay keeps port 11434.
  # The originals from the first setup stay in relay/setup-rollback.json for -Disable.
  Remove-ItemProperty -LiteralPath $runPath -Name 'Ollama' -ErrorAction SilentlyContinue
  if(Test-Path -LiteralPath $startupLink){Move-Item -LiteralPath $startupLink -Destination (Join-Path $DataDir ('relay/Ollama-startup-restored-'+[DateTime]::UtcNow.ToString('yyyyMMddHHmmss')+'.lnk'))}
  Set-ItemProperty -LiteralPath $runPath -Name 'AIPULSE Usage Relay' -Value ('"'+$App+'" '+$arguments)
  Register-RelayWatchdog $App $arguments
  $coverage=Start-RelayAndWait $App $arguments $config
  if($coverage -ne 'Full'){throw "Current capture coverage: $coverage. Check which listener owns each address in AI Pulse."}
  Write-Host 'Capture repaired: the relay owns 11434 again and the watchdog task restarts it if it stops.'
}elseif($Disable){
  Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
  Remove-ItemProperty -LiteralPath $runPath -Name 'AIPULSE Usage Relay' -ErrorAction SilentlyContinue
  if($rollback.OllamaRun){Set-ItemProperty -LiteralPath $runPath -Name 'Ollama' -Value $rollback.OllamaRun}
  if($rollback.StartupLink -and (Test-Path -LiteralPath $savedStartupLink)){
    if(Test-Path -LiteralPath $startupLink){throw 'An Ollama startup shortcut already exists; the saved original is retained for manual review.'}
    Move-Item -LiteralPath $savedStartupLink -Destination $startupLink
  }
  if(Test-Path -LiteralPath $configFile){Move-Item -LiteralPath $configFile -Destination ($configFile+'.disabled-'+[DateTime]::UtcNow.ToString('yyyyMMddHHmmss'))}
  Start-Process -FilePath (Join-Path $ollamaFolder 'ollama app.exe') -WindowStyle Hidden
  Write-Host 'Original Ollama startup restored. Launch AIPULSE again. Retained usage metadata is preserved.'
}else{
  try{
    if($rollback.StartupLink){
      # Literal, verified single-file move; preserve the user's original startup shortcut.
      if([IO.Path]::GetFullPath($savedStartupLink) -ne (Join-Path $DataDir 'relay/Ollama-startup.lnk')){throw 'Unexpected startup backup destination'}
      Move-Item -LiteralPath $startupLink -Destination $savedStartupLink
    }
    # BOM-free JSON is shared with the cross-platform .NET reader.
    [IO.File]::WriteAllText($configFile,($config | ConvertTo-Json),[Text.UTF8Encoding]::new($false))
    Remove-ItemProperty -LiteralPath $runPath -Name 'Ollama' -ErrorAction SilentlyContinue
    Set-ItemProperty -LiteralPath $runPath -Name 'AIPULSE Usage Relay' -Value ('"'+$App+'" '+$arguments)
    Register-RelayWatchdog $App $arguments
    $coverage=Start-RelayAndWait $App $arguments $config
    if($coverage -ne 'Full'){throw "Current capture coverage: $coverage. The setup could not verify every supported loopback address."}
    Write-Host 'Persistent capture is ready on the normal Ollama port 11434. Launch AIPULSE. Clients must keep using 11434; 11436 is private and bypasses capture. Models reload on their next request.'
  }catch{
    $failure=$_
    try{& $PSCommandPath -App $App -DataDir $DataDir -OllamaExecutable $OllamaExecutable -Disable -RestartOllama}catch{Write-Warning 'Automatic rollback did not finish; the saved original startup configuration remains under the local data folder relay/setup-rollback.json.'}
    throw $failure
  }
}
