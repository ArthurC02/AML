param([string[]]$Kind, [string[]]$Module, [string[]]$Object)
$ErrorActionPreference = 'Stop'

$repo = git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) { Write-Host 'test: run this inside the git repository.'; exit 2 }
. (Join-Path $PSScriptRoot 'unit-time.ps1')
$env:AmlTestModule = $null
function Split-List($values) { , @($values | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
$Kind = Split-List $Kind; $Module = Split-List $Module; $Object = Split-List $Object
$kinds = 'Unit', 'Integration', 'E2E', 'Architecture', 'Resilience', 'Performance'
$unknown = @($Kind | Where-Object { $kinds -notcontains $_ })
if ($unknown.Count -gt 0) { Write-Host "test: -Kind is one or more of $($kinds -join ', '), not $($unknown -join ', ')."; exit 2 }

$asked = [ordered]@{ Kind = $Kind; Module = $Module; Object = $Object }
$clauses = @(foreach ($name in $asked.Keys) { if ($asked[$name].Count -gt 0) { '(' + (($asked[$name] | ForEach-Object { "($name=$_)" }) -join '|') + ')' } })
if ($clauses.Count -eq 0) { Write-Host 'test: give -Module, -Object or -Kind; the whole suite is verify.ps1''s.'; exit 2 }
$filter = '/[' + ($clauses -join '&') + ']'
Write-Host "Running $filter."

$build = & dotnet build (Join-Path $repo 'tests/Aml.Tests/Aml.Tests.csproj') -nologo -v q 2>&1
if ($LASTEXITCODE -ne 0) { $build | Select-Object -Last 20 | ForEach-Object { Write-Host "  $_" }; Write-Host 'FAILED: build'; exit 1 }

$dll = Join-Path $repo 'tests/Aml.Tests/bin/Debug/net10.0/Aml.Tests.dll'
$xml = Join-Path ([IO.Path]::GetTempPath()) "aml-test-$([guid]::NewGuid().ToString('N')).xml"
& dotnet $dll -filter $filter -noLogo -result-xml $xml
$rc = $LASTEXITCODE
if (-not (Test-Path $xml)) { Write-Host "FAILED: no report (exit $rc)."; exit 1 }
$ran = @(([xml](Get-Content -Raw -Encoding UTF8 $xml)).assemblies.assembly.collection.test | Where-Object { $_ })
$fast = Test-UnitTime @($xml) $dll ([IO.Path]::GetTempPath())
Remove-Item $xml

function Get-Trait($test, [string]$name) { @($test.traits.trait | Where-Object { $_.name -eq $name } | ForEach-Object { $_.value }) }
$byModule = @($ran | Group-Object { Get-Trait $_ 'Module' })
foreach ($g in $byModule | Sort-Object Name) {
  $perKind = ($g.Group | Group-Object { Get-Trait $_ 'Kind' } | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', '
  Write-Host ("  {0,-20} {1,5} tests ({2})" -f $g.Name, $g.Count, $perKind)
}
$objectsRan = @($ran | ForEach-Object { Get-Trait $_ 'Object' } | Sort-Object -Unique)
$empty = @($Module | Where-Object { $byModule.Name -notcontains $_ }) + @($Object | Where-Object { $objectsRan -notcontains $_ })
if ($ran.Count -eq 0 -and $empty.Count -eq 0) { $empty = @('any') }
if ($empty.Count -gt 0) { Write-Host "FAILED: no test ran for $($empty -join ', ')."; exit 1 }
if ($rc -ne 0) { Write-Host "FAILED: tests (exit $rc)."; exit 1 }
if (-not $fast) { exit 1 }
Write-Host "PASSED: $($ran.Count) tests."
exit 0
