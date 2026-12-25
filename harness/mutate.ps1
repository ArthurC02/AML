param([Parameter(Mandatory = $true)][string[]]$File, [int]$Minutes = 30)
$ErrorActionPreference = 'Stop'

$repo = git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) { Write-Host 'mutate: run this inside the git repository.'; exit 2 }
$files = @($File -split ',' | ForEach-Object { ($_.Trim() -replace '\\', '/') -replace '^src/Aml\.Core/', '' } | Where-Object { $_ } | Sort-Object -Unique)
$bad = @($files | Where-Object { $_ -match '[*?]' -or -not (Test-Path -LiteralPath (Join-Path $repo "src/Aml.Core/$_") -PathType Leaf) })
if ($bad.Count -gt 0 -or $files.Count -eq 0) { Write-Host "mutate: name files of src/Aml.Core, not: $($bad -join ', ')"; exit 2 }
$modules = @($files | ForEach-Object { ($_ -split '/')[0] } | Sort-Object -Unique) -join ';'
$out = Join-Path $repo "StrykerOutput/$(Get-Date -Format 'yyyyMMdd-HHmmss')-$(git -C $repo rev-parse --short HEAD)"

$turn = New-Object Threading.Mutex($false, 'aml-mutate')
$mine = $false
try {
  try { $mine = $turn.WaitOne(0) } catch [Threading.AbandonedMutexException] { $mine = $true }
  if (-not $mine) {
    Write-Host 'mutate: another run is under way; waiting for its end.'
    try { $mine = $turn.WaitOne() } catch [Threading.AbandonedMutexException] { $mine = $true }
  }
  Write-Host "Mutating $($files.Count) file(s) against the Unit tests of $modules, at most $Minutes min."
  $env:AmlTestModule = $modules
  $argv = @('stryker', '--skip-version-check', '-O', "`"$out`"") + @($files | ForEach-Object { '-m', "`"**/$_`"" })
  Push-Location $repo
  try {
    & dotnet tool restore | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host 'mutate: dotnet tool restore failed.'; exit 1 }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $stryker = Start-Process dotnet -ArgumentList $argv -WorkingDirectory $repo -NoNewWindow -PassThru
    $null = $stryker.Handle
    if (-not $stryker.WaitForExit($Minutes * 60000)) {
      & taskkill /PID $stryker.Id /T /F | Out-Null
      Write-Host "mutate: ended after $Minutes min without a result. Name fewer files, or break the lines by hand."
      exit 1
    }
  }
  finally { Pop-Location }
  Write-Host ('mutate: {0:N0} s; report {1}. A timeout counts as detected: read that column before the score.' -f $clock.Elapsed.TotalSeconds, $out)
  exit $stryker.ExitCode
}
finally {
  $env:AmlTestModule = $null
  if ($mine) { $turn.ReleaseMutex() }
  $turn.Dispose()
}
