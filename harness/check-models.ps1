# Checks the TLA+ models of harness/models with TLC: every reachable state of each small world below
# (docs/plan/poc-delivery-plan.md#model-of-the-search-job, #model-of-the-page-store). -Model runs one of the two. Needs Java and
# tla2tools.jar, named by -Jar or AML_TLA_JAR.
param([string]$Jar = $env:AML_TLA_JAR, [ValidateSet('SearchRuns', 'PageMarkers')][string[]]$Model = @('SearchRuns', 'PageMarkers'), [int]$TimeoutSeconds = 600)
$ErrorActionPreference = 'Stop'
if (-not $Jar -or -not (Test-Path $Jar)) { throw 'Name tla2tools.jar with -Jar or AML_TLA_JAR (https://github.com/tlaplus/tlaplus/releases).' }

# Breaks: the properties a world must break one of, whichever TLC meets first ('' for none): a model that cannot find a known fault proves nothing.
$worlds = @(
    @{ Name = 'one-run'; Runs = '1'; Queries = 2; Lost = 1; Inputs = 1; Reruns = 1; SaveEach = 'TRUE'; Gap = 'FALSE'; Guarded = 'TRUE'; Breaks = '' },
    @{ Name = 'two-runs'; Runs = '1, 2'; Queries = 1; Lost = 1; Inputs = 0; Reruns = 0; SaveEach = 'TRUE'; Gap = 'TRUE'; Guarded = 'TRUE'; Breaks = '' },
    @{ Name = 'paused-past-the-lease'; Runs = '1'; Queries = 1; Lost = 2; Inputs = 1; Reruns = 1; SaveEach = 'TRUE'; Gap = 'TRUE'; Guarded = 'TRUE'; Breaks = '' },
    @{ Name = 'fault-stored-once-all-are-asked'; Runs = '1'; Queries = 2; Lost = 0; Inputs = 0; Reruns = 0; SaveEach = 'FALSE'; Gap = 'FALSE'; Guarded = 'FALSE'; Breaks = 'NoRepeatedAsk' },
    @{ Name = 'fault-unguarded-save'; Runs = '1'; Queries = 1; Lost = 1; Inputs = 0; Reruns = 0; SaveEach = 'TRUE'; Gap = 'TRUE'; Guarded = 'FALSE'; Breaks = 'CompletedStays|NoRunBehindAnEndedJob|SucceededIsCompleted|RunNamesItsRevision' },
    @{ Name = 'fault-nothing-written-after-an-announced-write'; Runs = '1, 2'; Queries = 1; Lost = 1; Inputs = 0; Reruns = 0; SaveEach = 'TRUE'; Gap = 'TRUE'; Guarded = 'TRUE'; Announces = 'FALSE'; Breaks = 'RunNamesItsRevision' }
) | ForEach-Object {
    $_ + @{ Model = 'SearchRuns'; Config = @"
SPECIFICATION Spec
CONSTANTS Runs = {$($_.Runs)} Queries = $($_.Queries) Pages = {1} MaxAttempts = 2 MaxLost = $($_.Lost) MaxFails = 1 MaxInputs = $($_.Inputs) MaxReruns = $($_.Reruns)
 SaveEach = $($_.SaveEach) GapInWrite = $($_.Gap) GuardedSave = $($_.Guarded) Announces = $(if ($_.Announces) { $_.Announces } else { 'TRUE' })
INVARIANTS NoRepeatedAsk OneRevisionPerRun RunNamesItsRevision TheCaseSaysWhatWasUnread NoRunBehindAnEndedJob SucceededIsCompleted NoPageBehindAnEndedJob
PROPERTIES CompletedStays $(if ($_.Name -eq 'one-run') { 'EveryRunEnds' })
CHECK_DEADLOCK FALSE
"@ }
}

# Specs: the module's definition that lists the world's processes. Off: the parts of the protocol taken out. Ends: PendingEnds is checked too.
$pageWorlds = @(
    @{ Name = 'submit-sweep-task'; Specs = 'SubmitSweepTask'; Faults = 1; Breaks = '' },
    @{ Name = 'two-submits-task'; Specs = 'TwoSubmitsTask'; Breaks = '' },
    @{ Name = 'two-submits-sweep'; Specs = 'TwoSubmitsSweep'; Breaks = '' },
    @{ Name = 'keep-task'; Specs = 'KeepTask'; Faults = 1; Breaks = '' },
    @{ Name = 'keep-sweep'; Specs = 'KeepSweep'; Faults = 1; Breaks = '' },
    @{ Name = 'keep-task-lost-answer'; Specs = 'KeepTask'; Lost = 1; Breaks = '' },
    @{ Name = 'bound-task'; Specs = 'BoundTask';Breaks = '' },
    @{ Name = 'bound-sweep'; Specs = 'BoundSweep';Breaks = '' },
    @{ Name = 'marker-over-sweep'; Specs = 'MarkerOverSweep'; Ends = $true; Breaks = '' },
    @{ Name = 'fault-no-page-no-marker'; Specs = 'SubmitSweepTask'; Abandoned = 0; Off = 'Remark'; Breaks = 'Listed' },
    @{ Name = 'fault-delete-by-name'; Specs = 'KeepTask'; Off = 'GenDelete'; Breaks = 'Listed' },
    @{ Name = 'fault-no-naming'; Specs = 'MarkerOverSweep'; Off = 'Naming'; Ends = $true; Breaks = 'PendingEnds' }
) | ForEach-Object {
    $w = @{ Faults = 0; Lost = 0; Abandoned = 1; Off = ''; Ends = $false }
    foreach ($key in $_.Keys) { $w[$key] = $_[$key] }
    $parts = 'Remark', 'Naming', 'GenDelete' | ForEach-Object { "$_ = $(if ($w.Off -eq $_) { 'FALSE' } else { 'TRUE' })" }
    $w + @{ Model = 'PageMarkers'; Config = @"
SPECIFICATION Spec
CONSTANTS Specs <- $($w.Specs) Grace = 1 Day = 1 Abandoned = $($w.Abandoned) ProcLife = 2 TMax = 3 Tries = 2 MaxAttempts = 1
 MaxFaults = $($w.Faults) MaxLost = $($w.Lost) $parts
INVARIANTS Listed KeptStays NoTransientFacts NoOlderFetch
PROPERTIES HeldToItsBound $(if ($w.Ends) { 'PendingEnds' })
CHECK_DEADLOCK FALSE
"@ }
}

$work = Join-Path ([IO.Path]::GetTempPath()) "aml-models-$PID"
New-Item -ItemType Directory $work | Out-Null
$failed = 0
try {
    Copy-Item (Join-Path $PSScriptRoot 'models/*.tla') $work
    foreach ($w in @($worlds) + @($pageWorlds) | Where-Object { $_.Model -in $Model }) {
        $w.Config | Set-Content -Encoding ascii (Join-Path $work "$($w.Name).cfg")
        $out = Join-Path $work "$($w.Name).out"
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $tlc = Start-Process java -NoNewWindow -PassThru -WorkingDirectory $work -RedirectStandardOutput $out -RedirectStandardError "$out.err" -ArgumentList `
            '-XX:+UseParallelGC', '-cp', "`"$((Resolve-Path $Jar).Path)`"", 'tlc2.TLC', '-workers', 'auto', '-noGenerateSpecTE', '-config', "$($w.Name).cfg", "$($w.Model).tla"
        if (-not $tlc.WaitForExit($TimeoutSeconds * 1000)) { $tlc.Kill(); $tlc.WaitForExit() }
        $text = Get-Content -Raw $out
        $states = if ($text -match 'generated, (\d+) distinct states found, \d+ states left on queue\.') { $Matches[1] } else { '?' }
        $broken = if ($text -match '(\w+) (?:is|were|was) violated') { $Matches[1] } elseif ($text -match 'No error has been found') { '' } else { 'not finished' }
        if ($broken -match "^($($w.Breaks))`$") { Write-Output "ok     $($w.Name): $states states$(if ($broken) { ", breaks $broken as it must" }), $([int]$watch.Elapsed.TotalSeconds) s" }
        else { Write-Output "FAILED $($w.Name): $states states, broken: '$broken'"; Write-Output $text; $failed++ }
    }
}
finally { Remove-Item -Recurse -Force $work }
exit $failed
