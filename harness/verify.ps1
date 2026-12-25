param([switch]$Head)
$ErrorActionPreference = 'Stop'

$repo = git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) { Write-Host 'verify: run this inside the git repository.'; exit 2 }
. (Join-Path $PSScriptRoot 'unit-time.ps1')
$env:AmlTestModule = $null
$id = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6)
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

function Invoke-Logged([string]$name, [string[]]$argv) {
  $quoted = $argv | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
  $p = Start-Process -FilePath 'dotnet' -ArgumentList $quoted -WorkingDirectory $dir -NoNewWindow -Wait -PassThru `
    -RedirectStandardOutput (Join-Path $logs "$name.log") -RedirectStandardError (Join-Path $logs "$name.err.log")
  return $p.ExitCode
}

function Read-Reports([string[]]$files) {
  $r = @{ Total = 0; Passed = 0; Failed = 0; Skipped = 0; Names = @() }
  foreach ($a in $files | ForEach-Object { ([xml](Get-Content -Raw -Encoding UTF8 $_)).assemblies.assembly }) {
    $r.Total += [int]$a.total; $r.Passed += [int]$a.passed; $r.Failed += [int]$a.failed; $r.Skipped += [int]$a.skipped
    $r.Names += @($a.collection.test | Where-Object { $_.result -eq 'Fail' } | ForEach-Object { $_.name })
  }
  return $r
}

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
    git -C $dir apply --index $patch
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
    @{ Name = 'test'; Args = @('test', '--solution', 'Aml.slnx', '--no-build', '--report-xunit-xml', '--results-directory', (Join-Path $logs 'test')) }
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
    $reports = @(Get-ChildItem (Join-Path $logs 'test') -Recurse -Filter '*.xml' -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
    $first = Read-Reports $reports
    $dll = Join-Path $dir 'tests/Aml.Tests/bin/Debug/net10.0/Aml.Tests.dll'
    if ($rc -eq 0) {
      $lines += "$t  total $($first.Total), passed $($first.Passed), failed 0, skipped $($first.Skipped)"
      if (-not (Test-UnitTime $reports $dll $logs)) { Write-Host "Logs: $logs"; $failed = $true; break }
      continue
    }
    $failed = $true
    Write-Host "FAILED: test (exit $rc, $($first.Failed) failing):" -ForegroundColor Red
    if ($first.Names.Count -eq 0) { Write-Host '  (no failing test in the report:the run itself failed, see test.log)' }
    $first.Names | ForEach-Object { Write-Host "  $_" }
    Write-Host "Logs: $logs"
  }
  if (-not $failed -and -not $env:AML_TLA_JAR) { $lines += 'models  not checked here (AML_TLA_JAR is not set): CI checks the ones this change touches' }
  elseif (-not $failed) {
    Write-Host '  models ...'
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $models = @(& (Join-Path $dir 'harness/check-models.ps1') -Since $(if ($Head) { 'HEAD~1' } else { 'HEAD' }))
    $failed = $LASTEXITCODE -ne 0
    if ($failed) { Write-Host 'FAILED: models' -ForegroundColor Red; $models | ForEach-Object { Write-Host "  $_" } }
    $lines += ('{0,-6} {1,6:N1}s' -f 'models', $sw.Elapsed.TotalSeconds); $lines += $models
  }
  if (-not $failed) { $lines | ForEach-Object { Write-Host $_ }; Write-Host 'VERIFIED'; $code = 0 }
} catch {
  Write-Host "verify: $_"; Write-Host "Logs: $logs"; $code = 1
} finally {
  foreach ($n in $envNames) { [Environment]::SetEnvironmentVariable($n, $saved[$n]) }
  if (Test-Path $dir) {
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
