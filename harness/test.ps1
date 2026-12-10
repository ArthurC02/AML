<#
  test.ps1: builds the test project once and runs some modules' tests (tests/Aml.Tests/<Layer>/<Module>/, namespace
  Aml.Tests.<Layer>.<Module>) with the xunit v3 runner's -namespace filters. The commit gate still runs the whole suite
  (verify.ps1). Runs from anywhere inside the repository, under Windows PowerShell 5.1 or PowerShell 7.

    harness/test.ps1 -Module Identity                  one module, every layer
    harness/test.ps1 -Module Pages,Cases -Layer Unit   two modules, one layer
    harness/test.ps1 -Changed [-Base <rev>]            the modules the files changed against -Base (default HEAD; staged,
                                                       unstaged and untracked) map to through harness/test-modules.txt

  Exit: 0 passed, 1 the build or a test failed or a module ran no test, 2 usage.
#>
param([string[]]$Module, [ValidateSet('Unit', 'Integration', 'E2E')][string]$Layer, [switch]$Changed, [string]$Base = 'HEAD')
$ErrorActionPreference = 'Stop'

$repo = git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) { Write-Host 'test: run this inside the git repository.'; exit 2 }
$Module = @($Module | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if (($Module.Count -gt 0) -eq [bool]$Changed) { Write-Host 'test: give either -Module <name>[,<name>] or -Changed.'; exit 2 }

# The modules one changed path runs: its own test folder, else the longest prefix in the map; "shared" or "unmapped" runs every module.
function Get-PathModules([string]$path, $map) {
  if ($path -match '^tests/Aml\.Tests/(Unit|Integration|E2E)/([^/]+)/') { return , @($Matches[2]) }
  $hit = $map | Where-Object { $path.StartsWith($_.Prefix, [StringComparison]::Ordinal) } |
    Sort-Object { $_.Prefix.Length } -Descending | Select-Object -First 1
  if (-not $hit) { return , @('unmapped') }
  return , @($hit.Modules)
}

$all = $false
if ($Changed) {
  $map = Get-Content -Encoding UTF8 (Join-Path $repo 'harness/test-modules.txt') | Where-Object { $_ -match '\S' -and $_ -notmatch '^\s*#' } |
    ForEach-Object { $p, $m = -split $_; [pscustomobject]@{ Prefix = $p; Modules = $m -split ',' } }
  $diff = @(git -C $repo -c core.safecrlf=false diff --name-only --no-renames $Base)
  if ($LASTEXITCODE -ne 0) { Write-Host "test: git diff against $Base failed."; exit 2 }
  $paths = @($diff + @(git -C $repo ls-files --others --exclude-standard) | Where-Object { $_ } | Sort-Object -Unique)
  if ($paths.Count -eq 0) { Write-Host "Nothing changed against $Base; no test to run."; exit 0 }
  Write-Host "Changed against ${Base}:"
  foreach ($path in $paths) {
    $mods = Get-PathModules $path $map
    if ($mods -contains 'shared' -or $mods -contains 'unmapped') { $all = $true; Write-Host "  $path -> every module ($mods)"; continue }
    # The Architecture guards read every source file, so any source change runs them.
    if ($path.StartsWith('src/')) { $mods = @($mods) + 'Architecture' }
    $Module += $mods; Write-Host "  $path -> $($mods -join ', ')"
  }
  $Module = @($Module | Sort-Object -Unique)
}
$layers = if ($Layer) { @($Layer) } else { @('Unit', 'Integration', 'E2E') }
if ($all) { Write-Host "Running every module$(if ($Layer) { " in $Layer" })." }
else { Write-Host "Running $($Module -join ', ')$(if ($Layer) { " in $Layer" })." }

$build = & dotnet build (Join-Path $repo 'tests/Aml.Tests/Aml.Tests.csproj') -nologo -v q 2>&1
if ($LASTEXITCODE -ne 0) { $build | Select-Object -Last 20 | ForEach-Object { Write-Host "  $_" }; Write-Host 'FAILED: build'; exit 1 }

$filters = @()
if ($all -and $Layer) { $filters = @('-namespace', "Aml.Tests.$Layer.*") }
elseif (-not $all) { foreach ($m in $Module) { foreach ($l in $layers) { $filters += '-namespace', "Aml.Tests.$l.$m" } } }
$xml = Join-Path ([IO.Path]::GetTempPath()) "aml-test-$([guid]::NewGuid().ToString('N')).xml"
& dotnet (Join-Path $repo 'tests/Aml.Tests/bin/Debug/net10.0/Aml.Tests.dll') @filters -noLogo -result-xml $xml
$rc = $LASTEXITCODE

# Tests per module from the runner's report: a requested module that ran no test is a failure (a misspelt or empty module).
$ran = @()
if (Test-Path $xml) { $ran = @(([xml](Get-Content -Raw -Encoding UTF8 $xml)).assemblies.assembly.collection.test); Remove-Item $xml }
$byModule = $ran | Group-Object { ($_.type -split '\.')[3] }
foreach ($g in $byModule | Sort-Object Name) {
  $perLayer = ($g.Group | Group-Object { ($_.type -split '\.')[2] } | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', '
  Write-Host ("  {0,-12} {1,5} tests ({2})" -f $g.Name, $g.Count, $perLayer)
}
$empty = if ($all) { @(if ($ran.Count -eq 0) { 'any' }) } else { @($Module | Where-Object { $byModule.Name -notcontains $_ }) }
if ($empty.Count -gt 0) { Write-Host "FAILED: no test ran for $($empty -join ', ')."; exit 1 }
if ($rc -ne 0) { Write-Host "FAILED: tests (exit $rc)."; exit 1 }
Write-Host "PASSED: $($ran.Count) tests."
exit 0
