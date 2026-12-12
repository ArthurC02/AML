<#
  test-modules.ps1: dot-sourced by test.ps1, verify.ps1 and mutate.ps1, with $repo set.
  Assert-NoTestSubset stops a run whose environment chooses a subset build of the tests (AmlTestKind or AmlTestModule
  non-blank, as tests/Aml.Tests/Aml.Tests.csproj reads them): only mutate.ps1 sets them, for its Stryker run alone.
  Get-PathModules maps a repository path to the test modules it runs (docs/plan/poc-delivery-plan.md#modules).
#>
function Assert-NoTestSubset([string]$runner) {
  foreach ($name in 'AmlTestKind', 'AmlTestModule') {
    $value = [Environment]::GetEnvironmentVariable($name)
    if ($value -and $value.Replace(';', '').Trim()) {
      Write-Host "${runner}: the environment sets $name ('$value'), which builds only a subset of the tests; remove it (only harness/mutate.ps1 sets it, for its own run)."
      exit 2
    }
  }
}

# The modules one changed path runs: its own test folder, its Context folder, else the longest prefix in the map ("*" one
# segment); "all" or a path nothing maps runs every module. The Contexts are those of the layout rule AML0016 reads.
$layout = Get-Content -Encoding UTF8 (Join-Path $repo 'build/Aml.Analyzers/Rules/test-layout.txt')
$contexts = @((($layout | Where-Object { $_ -match '^contexts ' }) -split '\s+') | Select-Object -Skip 1)
$map = Get-Content -Encoding UTF8 (Join-Path $repo 'harness/test-modules.txt') | Where-Object { $_ -match '\S' -and $_ -notmatch '^\s*#' } |
  ForEach-Object {
    $p, $m = -split $_
    [pscustomobject]@{ Prefix = $p; Pattern = '^' + ([regex]::Escape($p) -replace '\\\*', '[^/]+'); Modules = $m -split ',' }
  }
function Get-PathModules([string]$path) {
  if ($path -match '^tests/Aml\.Tests/(Unit|Integration|E2E|Architecture|Performance)/([^/]+)/') { return , @($Matches[2]) }
  if ($path -match '^src/[^/]+/([^/]+)/' -and $contexts -contains $Matches[1]) { return , @($Matches[1]) }
  $hit = $map | Where-Object { $path -match $_.Pattern } | Sort-Object { $_.Prefix.Length } -Descending | Select-Object -First 1
  if (-not $hit) { return , @('all') }
  return , @($hit.Modules)
}
