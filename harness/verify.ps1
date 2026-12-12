<#
  verify.ps1: verifies a change alone, in a temporary git worktree of HEAD, without the rest of
  the working tree: dotnet build (--no-incremental), dotnet format --verify-no-changes, dotnet test.
  A failing test run is rerun once (FAILED or FLAKY, with the failing test names). A Unit case over the unit time
  limit fails the run unless it passes within it on the warm rerun, and so does a run without an xunit XML report
  (unit-time.ps1).
  Runs from anywhere inside the repository, under Windows PowerShell 5.1 or PowerShell 7.

    harness/verify.ps1          verify the staged change (git diff --cached) applied on HEAD
    harness/verify.ps1 -Head    verify the HEAD commit as it is
    harness/verify.ps1 -Keep    keep the temporary worktree afterwards (combines with -Head)

  Exit: 0 verified (also FLAKY, printed loudly), 1 a step failed, 2 nothing staged / usage.
#>
param([switch]$Head, [switch]$Keep)
$ErrorActionPreference = 'Stop'

$repo = git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) { Write-Host 'verify: run this inside the git repository.'; exit 2 }
. (Join-Path $PSScriptRoot 'test-modules.ps1')
Assert-NoTestSubset 'verify'
$id =(Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6)
$tmp = [IO.Path]::GetTempPath()
$dir = Join-Path $tmp "aml-verify-$id"
$logs = Join-Path (Join-Path $tmp 'aml-verify-logs') $id

if (-not $Head) {
  git -C $repo diff --cached --quiet
  if ($LASTEXITCODE -eq 0) { Write-Host 'verify: nothing is staged. Stage the change (git add) or use -Head to verify HEAD.'; exit 2 }
  if ($LASTEXITCODE -ne 1) { Write-Host 'verify: git diff --cached failed.'; exit 2 }
  Write-Host 'Verifying the staged change on HEAD (added, deleted, file):'
  git -C $repo diff --cached --numstat | ForEach-Object { Write-Host "  $_" }
} else { Write-Host "Verifying HEAD $(git -C $repo rev-parse --short HEAD) as it is." }

# Run a native command in the worktree, its output in <name>.log / <name>.err.log; returns the exit code.
function Invoke-Logged([string]$name, [string[]]$argv) {
  $quoted = $argv | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
  $p = Start-Process -FilePath 'dotnet' -ArgumentList $quoted -WorkingDirectory $dir -NoNewWindow -Wait -PassThru `
    -RedirectStandardOutput (Join-Path $logs "$name.log") -RedirectStandardError (Join-Path $logs "$name.err.log")
  return $p.ExitCode
}

# Read the TRX reports of one test run: totals and failing test names.
function Read-Trx([string]$resultsDir) {
  $r = @{ Total = 0; Passed = 0; Failed = 0; Skipped = 0; Names = @() }
  foreach ($f in Get-ChildItem $resultsDir -Recurse -Filter '*.trx' -ErrorAction SilentlyContinue) {
    $x = [xml](Get-Content -Raw -Encoding UTF8 $f.FullName)
    $c = $x.TestRun.ResultSummary.Counters
    $r.Total += [int]$c.total; $r.Passed += [int]$c.passed; $r.Failed += [int]$c.failed; $r.Skipped += [int]$c.notExecuted
    $r.Names += @($x.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq 'Failed' } | ForEach-Object { $_.testName })
  }
  return $r
}

. (Join-Path $PSScriptRoot 'unit-time.ps1')
function Get-XunitReports([string]$resultsDir) {
  , @(Get-ChildItem $resultsDir -Recurse -Filter '*.xml' -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
}

# The script's own dotnet commands must leave no build servers behind, or the worktree cannot be removed.
$envNames = 'MSBUILDDISABLENODEREUSE', 'DOTNET_CLI_USE_MSBUILD_SERVER', 'UseSharedCompilation', 'DOTNET_CLI_TELEMETRY_OPTOUT'
$saved = @{}; foreach ($n in $envNames) { $saved[$n] = [Environment]::GetEnvironmentVariable($n) }
$code = 1
try {
  $env:MSBUILDDISABLENODEREUSE = '1'; $env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
  $env:UseSharedCompilation = 'false'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
  New-Item -ItemType Directory -Force $logs | Out-Null
  git -C $repo worktree add --quiet --detach $dir HEAD
  if ($LASTEXITCODE -ne 0) { throw 'git worktree add failed.' }
  if (-not $Head) {
    $patch = Join-Path $logs 'staged.patch'
    git -C $repo diff --cached --binary --no-color --no-ext-diff "--output=$patch"
    if ($LASTEXITCODE -ne 0) { throw 'git diff --cached failed.' }
    git -C $dir apply $patch
    if ($LASTEXITCODE -ne 0) { throw "git apply failed on $patch." }
  }
  $gjStaged = (-not $Head) -and [bool](git -C $repo diff --cached --name-only -- global.json)
  git -C $repo -c core.safecrlf=false diff --quiet HEAD -- global.json
  if ($LASTEXITCODE -eq 1 -and -not $gjStaged) {
    Copy-Item (Join-Path $repo 'global.json') (Join-Path $dir 'global.json') -Force
    Write-Host "global.json: using the working tree's (SDK $(((Get-Content -Raw (Join-Path $repo 'global.json')) | ConvertFrom-Json).sdk.version)), not HEAD's."
  }

  $steps = @(
    @{ Name = 'build'; Args = @('build', 'Aml.slnx', '--no-incremental', '--disable-build-servers', '-p:UseSharedCompilation=false') },
    @{ Name = 'format'; Args = @('format', 'Aml.slnx', '--verify-no-changes') },
    @{ Name = 'test'; Args = @('test', '--solution', 'Aml.slnx', '--no-build', '--report-xunit-trx', '--report-xunit-xml', '--results-directory', (Join-Path $logs 'test')) }
  )
  $lines = @(); $failed = $false
  foreach ($s in $steps) {
    Write-Host "  $($s.Name) ..."
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $rc = Invoke-Logged $s.Name $s.Args
    $t = '{0,-6} {1,6:N1}s' -f $s.Name, $sw.Elapsed.TotalSeconds
    if ($s.Name -ne 'test') {
      if ($rc -ne 0) {
        Write-Host "FAILED: $($s.Name) (exit $rc). Last lines of its output:" -ForegroundColor Red
        foreach ($f in "$($s.Name).err.log", "$($s.Name).log") { Get-Content -Encoding UTF8 (Join-Path $logs $f) -Tail 15 | ForEach-Object { Write-Host "  $_" } }
        Write-Host "Logs: $logs"; $failed = $true; break
      }
      $lines += $t; continue
    }
    $first = Read-Trx (Join-Path $logs 'test')
    $dll = Join-Path $dir 'tests/Aml.Tests/bin/Debug/net10.0/Aml.Tests.dll'
    if ($rc -eq 0) {
      $lines += "$t  total $($first.Total), passed $($first.Passed), failed 0, skipped $($first.Skipped)"
      if (-not (Test-UnitTime (Get-XunitReports (Join-Path $logs 'test')) $dll $logs)) { Write-Host "Logs: $logs"; $failed = $true; break }
      continue
    }
    Write-Host "  test failed (exit $rc, $($first.Failed) failing); rerunning once ..."
    $rerun = $s.Args[0..($s.Args.Count - 2)] + (Join-Path $logs 'test-rerun')
    $rc2 = Invoke-Logged 'test-rerun' $rerun
    $second = Read-Trx (Join-Path $logs 'test-rerun')
    if ($rc2 -eq 0) {
      Write-Host '!!!!! FLAKY: tests failed, then passed on the rerun. Failing in the first run:' -ForegroundColor Yellow
      if (-not (Test-UnitTime (Get-XunitReports (Join-Path $logs 'test-rerun')) $dll $logs)) { $failed = $true }
    }
    else { Write-Host "FAILED: tests failed twice ($($second.Failed) failing in the rerun). Failing in the first run:" -ForegroundColor Red; $failed = $true }
    if ($first.Names.Count -eq 0) { Write-Host '  (no failing test in the TRX report: the run itself failed, see test.log)' }
    $first.Names | ForEach-Object { Write-Host "  $_" }
    Write-Host "Logs: $logs"
    $lines += "$t  total $($first.Total), passed $($first.Passed), failed $($first.Failed)" + $(if ($rc2 -eq 0) { "  FLAKY (rerun: total $($second.Total), passed $($second.Passed), failed $($second.Failed), skipped $($second.Skipped))" } else { '' })
  }
  if (-not $failed) { $lines | ForEach-Object { Write-Host $_ }; Write-Host 'VERIFIED'; $code = 0 }
} catch {
  Write-Host "verify: $_"; Write-Host "Logs: $logs"; $code = 1
} finally {
  foreach ($n in $envNames) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) }
  if ($Keep) { Write-Host "Kept worktree: $dir  (remove: git worktree remove --force `"$dir`")" }
  elseif (Test-Path $dir) {
    git -C $repo worktree remove --force $dir
    for ($i = 0; $i -lt 5 -and (Test-Path $dir); $i++) {
      Start-Sleep -Seconds 1
      try { Remove-Item -Recurse -Force $dir -ErrorAction Stop } catch { }
    }
    git -C $repo worktree prune
    if (Test-Path $dir) { Write-Host "verify: could not remove $dir; delete it later, then run git worktree prune." }
  }
}
exit $code
