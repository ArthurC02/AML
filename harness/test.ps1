<#
  test.ps1: builds the test project once and runs the tests whose tags match (docs/plan/poc-delivery-plan.md#modules): every
  test class carries the traits Kind, Module and Object, filtered here with the xunit v3 runner's query filter. It is the
  inner loop; the commit gate runs everything (verify.ps1). Runs from anywhere inside the repository, under Windows
  PowerShell 5.1 or PowerShell 7.

    harness/test.ps1 -Module Cases                     one module, every kind
    harness/test.ps1 -Module Search,Cases -Kind Unit   two modules, one kind
    harness/test.ps1 -Kind Architecture                one kind, every module
    harness/test.ps1 -Object CaseService               the classes that name an object (a product type's simple name)
    harness/test.ps1 -Changed [-Base <rev>]            the modules the files changed against -Base (default HEAD; staged,
                                                       unstaged and untracked) map to: a test under <Kind>/<Module>/ its
                                                       module, src/<project>/<Context>/ that Context, else the longest line
                                                       of harness/test-modules.txt; "all" or a path nothing maps runs all
    harness/test.ps1 -ChangedObjects [-Base <rev>]     the classes naming a type a changed product or analyzer source
                                                       declares, and the changed test classes; any other changed path
                                                       runs what -Changed runs for it

  -Kind narrows any of them; under -Changed or -ChangedObjects a selected module or object with no test of that kind is
  printed, not failed. A Unit case over the unit time limit fails the run unless it passes within it on the warm
  rerun (unit-time.ps1).
  Exit: 0 passed or nothing changed, 1 the build or a test failed, a Unit case was not cleared warm, nothing ran, or a
  module or object asked for by name ran no test, 2 usage.
#>
param([string[]]$Kind, [string[]]$Module, [string[]]$Object, [switch]$Changed, [switch]$ChangedObjects, [string]$Base = 'HEAD')
$ErrorActionPreference = 'Stop'

$repo = git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) { Write-Host 'test: run this inside the git repository.'; exit 2 }
. (Join-Path $PSScriptRoot 'test-modules.ps1')
Assert-NoTestSubset 'test'
function Split-List($values) { , @($values | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
$Kind = Split-List $Kind; $Module = Split-List $Module; $Object = Split-List $Object
$kinds = 'Unit', 'Integration', 'E2E', 'Architecture', 'Performance'
$unknown = @($Kind | Where-Object { $kinds -notcontains $_ })
if ($unknown.Count -gt 0) { Write-Host "test: -Kind is one or more of $($kinds -join ', '), not $($unknown -join ', ')."; exit 2 }
$picked = @(@((($Module.Count -gt 0) -or ($Object.Count -gt 0)), [bool]$Changed, [bool]$ChangedObjects) | Where-Object { $_ })
if ($picked.Count -gt 1 -or ($picked.Count -eq 0 -and $Kind.Count -eq 0)) {
  Write-Host 'test: give -Module/-Object, -Changed or -ChangedObjects (each narrowed by -Kind), or -Kind alone.'; exit 2
}
$byChange = $Changed -or $ChangedObjects

function Get-ChangedPaths {
  $diff = @(git -C $repo -c core.safecrlf=false diff --name-only --no-renames $Base)
  if ($LASTEXITCODE -ne 0) { Write-Host "test: git diff against $Base failed."; exit 2 }
  return , @($diff + @(git -C $repo ls-files --others --exclude-standard) | Where-Object { $_ } | Sort-Object -Unique)
}

# A type declaration, after any attributes on its line; nested and private types come too, as harmless extra objects.
$declared = '^\s*(?:\[[^\]]*\]\s*)*(?:(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|ref|file)\s+)*(?:class|record|struct|interface|enum)\s+(?:class\s+|struct\s+)?([A-Z]\w*)'
function Get-Declared([string]$path) { @(Get-Content -Encoding UTF8 (Join-Path $repo $path) | ForEach-Object { if ($_ -match $declared) { $Matches[1] } }) }

$all = $false
$classes = @()
function Add-PathModules([string]$path, [string]$why) {
  $mods = Get-PathModules $path
  if ($mods -contains 'all') { $script:all = $true } else { $script:Module += $mods }
  Write-Host "  $path -> module $($mods -join ', ')$why"
}
if ($byChange) {
  $paths = Get-ChangedPaths
  if ($paths.Count -eq 0) { Write-Host "Nothing changed against $Base; no test to run."; exit 0 }
  Write-Host "Changed against ${Base}:"
  foreach ($path in $paths) {
    $source = $path -like '*.cs' -and (Test-Path (Join-Path $repo $path))
    if (-not ($ChangedObjects -and $source)) { Add-PathModules $path $(if ($ChangedObjects) { ' (not a source file)' }); continue }
    $names = Get-Declared $path
    if ($path -match '^(src|build/Aml\.Analyzers)/' -and $names.Count -gt 0) { $Object += $names; Write-Host "  $path -> objects $($names -join ', ')"; continue }
    $tests = @($names | Where-Object { $_ -like '*Tests' })
    if ($path -match '^tests/Aml\.Tests/(Unit|Integration|E2E|Architecture|Performance)/' -and $tests.Count -gt 0) {
      $ns = (Get-Content -Encoding UTF8 (Join-Path $repo $path) | Where-Object { $_ -match '^namespace ([\w.]+);' } | Select-Object -First 1) -replace '^namespace ([\w.]+);.*', '$1'
      $classes += @($tests | ForEach-Object { "$ns.$_" })
      Write-Host "  $path -> classes $($tests -join ', ')"; continue
    }
    Add-PathModules $path ' (no product or analyzer type, no test class: what -Changed runs)'
  }
  $Module = @($Module | Sort-Object -Unique)
  $Object = @($Object | Sort-Object -Unique)
}

# Query filters, ORed by the runner: over the traits (/[(Kind=…)&(Module=…)], /[(Kind=…)&(Object=…)]; the runner takes no
# trait part after a path), and one path /assembly/namespace/class a changed test class, kept only where its kind is asked.
function Join-Traits([string]$name, $values) { if ($values.Count -eq 0) { return $null }; '(' + (($values | ForEach-Object { "($name=$_)" }) -join '|') + ')' }
function Get-TraitFilter($clauses) { $c = @($clauses | Where-Object { $_ }); if ($c.Count -gt 0) { '/[' + ($c -join '&') + ']' } }
$kindClause = Join-Traits 'Kind' $Kind
$filters = @()
if ($all) { $f = Get-TraitFilter @($kindClause); if ($f) { $filters += '-filter', $f } }
elseif ($byChange) {
  if ($Module.Count -gt 0) { $filters += '-filter', (Get-TraitFilter @($kindClause, (Join-Traits 'Module' $Module))) }
  if ($Object.Count -gt 0) { $filters += '-filter', (Get-TraitFilter @($kindClause, (Join-Traits 'Object' $Object))) }
  foreach ($c in $classes) {
    $ns, $cls = $c -replace '\.([^.]+)$', '|$1' -split '\|'
    if ($Kind.Count -eq 0 -or $Kind -contains ($ns -split '\.')[2]) { $filters += '-filter', "/*/$ns/$cls" }
    else { Write-Host "  $c is not of the kind asked." }
  }
}
else { $filters += '-filter', (Get-TraitFilter @($kindClause, (Join-Traits 'Module' $Module), (Join-Traits 'Object' $Object))) }
if ($all) { Write-Host "Running every module$(if ($Kind) { " in $($Kind -join ', ')" })." }
else { Write-Host "Running $($filters | Where-Object { $_ -ne '-filter' })." }

$build = & dotnet build (Join-Path $repo 'tests/Aml.Tests/Aml.Tests.csproj') -nologo -v q 2>&1
if ($LASTEXITCODE -ne 0) { $build | Select-Object -Last 20 | ForEach-Object { Write-Host "  $_" }; Write-Host 'FAILED: build'; exit 1 }

$ran = @()
$fast = $true
if ($filters.Count -gt 0 -or $all) {
  $dll = Join-Path $repo 'tests/Aml.Tests/bin/Debug/net10.0/Aml.Tests.dll'
  $xml = Join-Path ([IO.Path]::GetTempPath()) "aml-test-$([guid]::NewGuid().ToString('N')).xml"
  & dotnet $dll @filters -noLogo -result-xml $xml
  $rc = $LASTEXITCODE
  if (Test-Path $xml) {
    $ran = @(([xml](Get-Content -Raw -Encoding UTF8 $xml)).assemblies.assembly.collection.test)
    . (Join-Path $PSScriptRoot 'unit-time.ps1')
    $fast = Test-UnitTime @($xml) $dll ([IO.Path]::GetTempPath())
    Remove-Item $xml
  }
}
else { $rc = 0 }

# Tests per module and kind from the runner's report, by the tests' traits. A module or object asked for by name that ran
# no test is a failure (misspelt, or nothing tagged with it); one a change selected is only printed.
function Get-Trait($test, [string]$name) { @($test.traits.trait | Where-Object { $_.name -eq $name } | ForEach-Object { $_.value }) }
$byModule = $ran | Group-Object { Get-Trait $_ 'Module' }
foreach ($g in $byModule | Sort-Object Name) {
  $perKind = ($g.Group | Group-Object { Get-Trait $_ 'Kind' } | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', '
  Write-Host ("  {0,-20} {1,5} tests ({2})" -f $g.Name, $g.Count, $perKind)
}
$objectsRan = @($ran | ForEach-Object { Get-Trait $_ 'Object' } | Sort-Object -Unique)
$noModule = @(if (-not $all) { $Module | Where-Object { $byModule.Name -notcontains $_ } })
$noObject = @($Object | Where-Object { $objectsRan -notcontains $_ })
$empty = @()
if ($byChange) {
  $what = if ($Kind) { "none of kind $($Kind -join ', ')" } else { 'no test' }
  if ($noModule) { Write-Host "  Modules with ${what}: $($noModule -join ', ')." }
  if ($noObject) { Write-Host "  Objects with ${what}: $($noObject -join ', ')." }
}
else { $empty = @($noModule + $noObject) }
if ($ran.Count -eq 0) { $empty += 'any' }
if ($empty.Count -gt 0) { Write-Host "FAILED: no test ran for $($empty -join ', ')."; exit 1 }
if ($rc -ne 0) { Write-Host "FAILED: tests (exit $rc)."; exit 1 }
if (-not $fast) { exit 1 }
Write-Host "PASSED: $($ran.Count) tests."
exit 0
