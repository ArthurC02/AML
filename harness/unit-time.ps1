$UnitTimeLimit = 0.2
$UnitTimeReruns = 3

function Read-TestCases([string]$file) { ([xml](Get-Content -Raw -Encoding UTF8 $file)).assemblies.assembly.collection.test | Where-Object { $_ } }

function Get-SlowUnitCases([string[]]$resultFiles) {
  foreach ($file in $resultFiles) {
    $tests = @(Read-TestCases $file)
    $tests | Where-Object {
      [double]$_.time -gt $UnitTimeLimit -and @($_.traits.trait | Where-Object { $_.name -eq 'Kind' -and $_.value -eq 'Unit' }).Count -gt 0
    } | ForEach-Object { [pscustomobject]@{ Class = $_.type; Name = $_.name; Seconds = [double]$_.time; Warm = 'not run'; State = 'slow' } }
  }
}

function Get-WarmRun([string]$testDll, [string]$workDir, [string[]]$classes) {
  $xml = Join-Path $workDir "unit-time-$([guid]::NewGuid().ToString('N')).xml"
  $classArgs = @($classes | ForEach-Object { '-class', $_ })
  $env:AML_UNIT_WARM_UP = '1'
  try { & dotnet $testDll @classArgs -parallel none -noLogo -result-xml $xml | Out-Null }
  finally { Remove-Item Env:AML_UNIT_WARM_UP }
  $results = @{}
  if (-not (Test-Path $xml)) { return $results }
  Read-TestCases $xml | ForEach-Object { $results[$_.name] = $_ }
  Remove-Item $xml
  return $results
}

function Set-WarmResult($case, $test) {
  $case.State = if ($null -eq $test -or $test.result -ne 'Pass') { 'failed' } elseif ([double]$test.time -le $UnitTimeLimit) { 'cleared' } else { 'slow' }
  $case.Warm = if ($null -eq $test) { 'not run' } elseif ($test.result -ne 'Pass') { "$($test.result) on the rerun" } else { '{0:N3} s' -f [double]$test.time }
}

function Test-UnitTime([string[]]$resultFiles, [string]$testDll, [string]$workDir) {
  $missing = @($resultFiles | Where-Object { -not $_ -or -not (Test-Path $_) })
  if (@($resultFiles).Count -eq 0 -or $missing.Count -gt 0) {
    Write-Host "FAILED: unit time: no xunit XML report to read ($(@($resultFiles).Count) given, $($missing.Count) missing)." -ForegroundColor Red
    return $false
  }
  $cases = @(Get-SlowUnitCases $resultFiles)
  if ($cases.Count -eq 0) { Write-Host "  unit time: no Unit case over $UnitTimeLimit s."; return $true }
  foreach ($round in 1..$UnitTimeReruns) {
    $slow = @($cases | Where-Object { $_.State -eq 'slow' })
    if ($slow.Count -eq 0) { break }
    $classes = @($slow | ForEach-Object { $_.Class } | Sort-Object -Unique)
    Write-Host "  unit time: $($slow.Count) Unit case(s) over $UnitTimeLimit s; rerun $round of at most $UnitTimeReruns of their $($classes.Count) class(es), warm, one test at a time ..."
    $results = Get-WarmRun $testDll $workDir $classes
    $slow | ForEach-Object { Set-WarmResult $_ $results[$_.Name] }
  }
  $line = { '    {0} {1}: cold {2:N3} s, warm {3}' -f ($_.Class -replace '^Aml\.Tests\.', ''), ($_.Name -replace '^.*?\.([^.(]+(\(.*)?)$', '$1'), $_.Seconds, $_.Warm }
  $over = @($cases | Where-Object { $_.State -ne 'cleared' })
  Write-Host "  unit time: $($cases.Count - $over.Count) of $($cases.Count) cleared warm."
  if ($over.Count -eq 0) { return $true }
  Write-Host "FAILED: Unit case(s) not cleared warm (over $UnitTimeLimit s in each of $UnitTimeReruns runs, not passing or not run):" -ForegroundColor Red
  $over | ForEach-Object $line | ForEach-Object { Write-Host $_ }
  return $false
}
