#Requires -RunAsAdministrator
<#
  Puts one computer's history on the AI Pulse Hub back from a backup.
    .\restore-hub.ps1                                    lists the Hub's backups
    .\restore-hub.ps1 -Computer NAME                     restores the newest one
    .\restore-hub.ps1 -Computer NAME -From D:\copy.db.gz restores that file
  The replaced history is kept. The Hub is stopped only while the backup is put back.
#>
param([string]$Computer, [string]$From, [switch]$AnyHost,
  [string]$Data = "$env:ProgramData\AIPULSE\hub", [string]$App = "$env:ProgramFiles\AIPULSE Services\hub\AiPulse.exe")
$ErrorActionPreference = 'Stop'
function Pulse([string[]]$Options) {
  # A window program returns at once and prints nothing unless its output is read like this.
  $info = New-Object Diagnostics.ProcessStartInfo $App
  $info.Arguments = (($Options + '--data-dir' + $Data) | ForEach-Object { '"' + $_.TrimEnd('\') + '"' }) -join ' '
  $info.UseShellExecute = $false; $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true
  $run = [Diagnostics.Process]::Start($info)
  $problem = $run.StandardError.ReadToEndAsync(); $run.StandardOutput.ReadToEnd().TrimEnd(); $run.WaitForExit()
  if ($run.ExitCode -ne 0) { throw ($problem.Result.Trim() -replace '^\w+Exception: ', '') }
}
if (-not $Computer) { Pulse @('--list-hub-backups'); return }
$options = @('--restore-hub', $Computer)
if ($From) { $options += '--from', (Resolve-Path -LiteralPath $From).ProviderPath }
if ($AnyHost) { $options += '--any-host' }
Stop-Service AIPULSEHub
try { Pulse $options } finally { Start-Service AIPULSEHub }
"The Hub is $((Get-Service AIPULSEHub).Status.ToString().ToLower())."
