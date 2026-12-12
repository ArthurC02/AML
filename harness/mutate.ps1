<#
  mutate.ps1: mutation-tests one file of src/Aml.Core with Stryker against a subset build of the tests
  (docs/plan/poc-delivery-plan.md#measuring-the-tests): AmlTestKind and AmlTestModule are set in the Stryker process's
  environment only, never in this session, so no later build or gate sees them. Runs from anywhere inside the
  repository, under Windows PowerShell 5.1 or PowerShell 7.

    harness/mutate.ps1 -File PartiesAndLists/Retrieval/ProfileMerge.cs        Unit tests of the file's module
    harness/mutate.ps1 -File <file> -Kind Unit,Integration -Module Cases      the kinds and modules given
    harness/mutate.ps1 -File <file> -All                                      the whole suite, no subset
    harness/mutate.ps1 -File <file> -Config stryker-config.json               another Stryker configuration

  -File is the path under src/Aml.Core, as Stryker's -m takes it. The module is the file's Context folder, by the rule
  test.ps1 -Changed reads (test-modules.ps1); a file that maps to every module runs the kind without a module.
  Prints the tests Stryker found, its score and the wall time. Exit: Stryker's, 2 usage.
#>
param([Parameter(Mandatory = $true)][string]$File, [string[]]$Kind = @('Unit'), [string[]]$Module, [switch]$All,
  [string]$Config = 'stryker-new-logic.json')
$ErrorActionPreference = 'Stop'

$repo = git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) { Write-Host 'mutate: run this inside the git repository.'; exit 2 }
. (Join-Path $PSScriptRoot 'test-modules.ps1')
$File = ($File -replace '\\', '/') -replace '^\*\*/', '' -replace '^src/Aml\.Core/', ''
if (-not (Test-Path (Join-Path $repo "src/Aml.Core/$File") -PathType Leaf)) { Write-Host "mutate: src/Aml.Core/$File is no file."; exit 2 }
if (-not (Test-Path (Join-Path $repo $Config) -PathType Leaf)) { Write-Host "mutate: $Config is no file at the repository root."; exit 2 }

$Kind = @($Kind | ForEach-Object { $_ -split '[,;]' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$Module = @($Module | ForEach-Object { $_ -split '[,;]' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if ($Module.Count -eq 0) { $Module = @(Get-PathModules "src/Aml.Core/$File" | Where-Object { $_ -ne 'all' }) }
$subset = if ($All) { 'the whole suite' } else { "kind $($Kind -join ';'), module $(if ($Module) { $Module -join ';' } else { 'every' })" }
Write-Host "Mutating src/Aml.Core/$File against $subset ($Config)."

& dotnet tool restore | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Host 'mutate: dotnet tool restore failed.'; exit 1 }

$psi = New-Object System.Diagnostics.ProcessStartInfo 'dotnet'
$psi.Arguments = "stryker -f `"$Config`" -m `"**/$File`" --skip-version-check"
$psi.WorkingDirectory = $repo
$psi.UseShellExecute = $false
$psi.RedirectStandardOutput = $true
foreach ($name in 'AmlTestKind', 'AmlTestModule') { $psi.EnvironmentVariables.Remove($name) }
if (-not $All) {
  $psi.EnvironmentVariables['AmlTestKind'] = $Kind -join ';'
  if ($Module) { $psi.EnvironmentVariables['AmlTestModule'] = $Module -join ';' }
}

$clock = [Diagnostics.Stopwatch]::StartNew()
$process = [Diagnostics.Process]::Start($psi)
$found = $null; $score = $null
while ($null -ne ($line = $process.StandardOutput.ReadLine())) {
  Write-Host $line
  if ($line -match 'tests? found\D*(\d+)|(\d+)\s+tests? found') { $found = "$($Matches[1])$($Matches[2])" }
  if ($line -match 'mutation score is ([\d.,]+ ?%)') { $score = $Matches[1] }
}
$process.WaitForExit()
$clock.Stop()
Write-Host ("mutate: {0}; tests found {1}; score {2}; wall time {3:N0} s; Stryker exit {4}." -f $subset,
  $(if ($found) { $found } else { 'not printed' }), $(if ($score) { $score } else { 'not printed' }), $clock.Elapsed.TotalSeconds, $process.ExitCode)
exit $process.ExitCode
