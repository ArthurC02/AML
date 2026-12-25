# Checks the TLA+ model harness/models/SearchRuns.tla with TLC: every reachable state of each small world below
# (docs/plan/poc-delivery-plan.md#model-of-the-search-job). Needs Java and tla2tools.jar, named by -Jar or AML_TLA_JAR.
param([string]$Jar = $env:AML_TLA_JAR, [int]$TimeoutSeconds = 600)
$ErrorActionPreference = 'Stop'
if (-not $Jar -or -not (Test-Path $Jar)) { throw 'Name tla2tools.jar with -Jar or AML_TLA_JAR (https://github.com/tlaplus/tlaplus/releases).' }

# Breaks: the properties a world must break one of, whichever TLC meets first ('' for none): a model that cannot find a known fault proves nothing.
$worlds = @(
    @{ Name = 'one-run'; Runs = '1'; Lost = 1; Inputs = 1; Reruns = 1; StoreFirst = 'TRUE'; Gap = 'FALSE'; Guarded = 'TRUE'; Breaks = '' },
    @{ Name = 'two-runs'; Runs = '1, 2'; Lost = 1; Inputs = 0; Reruns = 0; StoreFirst = 'TRUE'; Gap = 'FALSE'; Guarded = 'TRUE'; Breaks = '' },
    @{ Name = 'paused-past-the-lease'; Runs = '1'; Lost = 2; Inputs = 1; Reruns = 1; StoreFirst = 'TRUE'; Gap = 'TRUE'; Guarded = 'TRUE'; Breaks = '' },
    @{ Name = 'fault-submit-before-store'; Runs = '1'; Lost = 0; Inputs = 0; Reruns = 0; StoreFirst = 'FALSE'; Gap = 'FALSE'; Guarded = 'FALSE'; Breaks = 'NoRepeatedAsk' },
    @{ Name = 'fault-unguarded-save'; Runs = '1'; Lost = 1; Inputs = 0; Reruns = 0; StoreFirst = 'TRUE'; Gap = 'TRUE'; Guarded = 'FALSE'; Breaks = 'CompletedStays|NoRunBehindAnEndedJob|SucceededIsCompleted|RunNamesItsRevision' }
)

$work = Join-Path ([IO.Path]::GetTempPath()) "aml-models-$PID"
New-Item -ItemType Directory $work | Out-Null
$failed = 0
try {
    Copy-Item (Join-Path $PSScriptRoot 'models/SearchRuns.tla') $work
    foreach ($w in $worlds) {
        @"
SPECIFICATION Spec
CONSTANTS Runs = {$($w.Runs)} Pages = {1} MaxAttempts = 2 MaxLost = $($w.Lost) MaxFails = 1 MaxInputs = $($w.Inputs) MaxReruns = $($w.Reruns)
 StoreFirst = $($w.StoreFirst) GapInWrite = $($w.Gap) GuardedSave = $($w.Guarded)
INVARIANTS NoRepeatedAsk OneRevisionPerRun RunNamesItsRevision NoRunBehindAnEndedJob SucceededIsCompleted NoPageBehindAnEndedJob
PROPERTIES CompletedStays $(if ($w.Name -eq 'one-run') { 'EveryRunEnds' })
CHECK_DEADLOCK FALSE
"@ | Set-Content -Encoding ascii (Join-Path $work "$($w.Name).cfg")
        $out = Join-Path $work "$($w.Name).out"
        $tlc = Start-Process java -NoNewWindow -PassThru -WorkingDirectory $work -RedirectStandardOutput $out -RedirectStandardError "$out.err" -ArgumentList `
            '-XX:+UseParallelGC', '-cp', "`"$((Resolve-Path $Jar).Path)`"", 'tlc2.TLC', '-workers', 'auto', '-noGenerateSpecTE', '-config', "$($w.Name).cfg", 'SearchRuns.tla'
        if (-not $tlc.WaitForExit($TimeoutSeconds * 1000)) { $tlc.Kill(); $tlc.WaitForExit() }
        $text = Get-Content -Raw $out
        $states = if ($text -match 'generated, (\d+) distinct states found, \d+ states left on queue\.') { $Matches[1] } else { '?' }
        $broken = if ($text -match '(\w+) (?:is|were) violated') { $Matches[1] } elseif ($text -match 'No error has been found') { '' } else { 'not finished' }
        if ($broken -match "^($($w.Breaks))`$") { Write-Output "ok     $($w.Name): $states states$(if ($broken) { ", breaks $broken as it must" })" }
        else { Write-Output "FAILED $($w.Name): $states states, broken: '$broken'"; Write-Output $text; $failed++ }
    }
}
finally { Remove-Item -Recurse -Force $work }
exit $failed
