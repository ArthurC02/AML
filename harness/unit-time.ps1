<#
  unit-time.ps1: the unit time guard both runners dot-source (docs/plan/poc-delivery-plan.md#speed-and-determinism). A Unit
  case is judged warm: one over $UnitTimeLimit seconds in an xunit result file has its class run once more, in one
  process with only those classes, one test at a time, warmed first by the assembly fixture UnitWarmUp under the switch
  AML_UNIT_WARM_UP. A case is cleared only if it passes on that rerun within the limit, and each one cleared is printed
  cold and warm; one over the limit, failed, skipped or not run there fails the guard, as does a run without a report.
  Windows PowerShell 5.1 or PowerShell 7.
#>
$UnitTimeLimit = 0.2

# The Unit cases of xunit v3 result files (-result-xml, --report-xunit-xml) over the limit: class, method, name and seconds.
function Get-SlowUnitCases([string[]]$resultFiles) {
  foreach ($file in $resultFiles) {
    $tests = @(([xml](Get-Content -Raw -Encoding UTF8 $file)).assemblies.assembly.collection.test)
    $tests | Where-Object {
      [double]$_.time -gt $UnitTimeLimit -and @($_.traits.trait | Where-Object { $_.name -eq 'Kind' -and $_.value -eq 'Unit' }).Count -gt 0
    } | ForEach-Object { [pscustomobject]@{ Class = $_.type; Method = $_.method; Name = $_.name; Seconds = [double]$_.time } }
  }
}

# Returns $true when the reports exist and no Unit case is over the limit, or every one that was passes within it on the
# warm rerun of its classes.
function Test-UnitTime([string[]]$resultFiles, [string]$testDll, [string]$workDir) {
  $missing = @($resultFiles | Where-Object { -not $_ -or -not (Test-Path $_) })
  if (@($resultFiles).Count -eq 0 -or $missing.Count -gt 0) {
    Write-Host "FAILED: unit time: no xunit XML report to read ($(@($resultFiles).Count) given, $($missing.Count) missing)." -ForegroundColor Red
    return $false
  }
  $slow = @(Get-SlowUnitCases $resultFiles)
  if ($slow.Count -eq 0) { Write-Host "  unit time: no Unit case over $UnitTimeLimit s."; return $true }
  $classes = @($slow | ForEach-Object { $_.Class } | Sort-Object -Unique)
  Write-Host "  unit time: $($slow.Count) Unit case(s) over $UnitTimeLimit s; rerunning their $($classes.Count) class(es) once, warm, one test at a time ..."
  $xml = Join-Path $workDir "unit-time-$([guid]::NewGuid().ToString('N')).xml"
  $classArgs = @($classes | ForEach-Object { '-class', $_ })
  $env:AML_UNIT_WARM_UP = '1'
  try { & dotnet $testDll @classArgs -parallel none -noLogo -result-xml $xml | Out-Null; $rc = $LASTEXITCODE }
  finally { Remove-Item Env:AML_UNIT_WARM_UP }
  $again = @{}
  if (Test-Path $xml) {
    foreach ($t in @(([xml](Get-Content -Raw -Encoding UTF8 $xml)).assemblies.assembly.collection.test)) {
      if ($t) { $again[$t.name] = [pscustomobject]@{ Result = $t.result; Seconds = [double]$t.time } }
    }
    Remove-Item $xml
  }
  $over = @()
  foreach ($c in $slow) {
    $second = $again[$c.Name]
    $warm = if ($null -eq $second) { "not run (rerun exit $rc)" } elseif ($second.Result -ne 'Pass') { "$($second.Result) on the rerun" } else { '{0:N3} s' -f $second.Seconds }
    $line = '{0} {1}: cold {2:N3} s, warm {3}' -f ($c.Class -replace '^Aml\.Tests\.', ''), ($c.Name -replace '^.*?\.([^.(]+(\(.*)?)$', '$1'), $c.Seconds, $warm
    if ($null -ne $second -and $second.Result -eq 'Pass' -and $second.Seconds -le $UnitTimeLimit) { Write-Host "    cleared: $line" }
    else { $over += $line }
  }
  if ($over.Count -eq 0) { return $true }
  Write-Host "FAILED: Unit case(s) not cleared warm (over $UnitTimeLimit s, not passing or not run):" -ForegroundColor Red
  $over | ForEach-Object { Write-Host "    $_" }
  return $false
}
