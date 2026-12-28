param([ValidateSet('SearchRuns', 'DocumentMarkers')][string[]]$Model = @('SearchRuns', 'DocumentMarkers'), [string]$Since, [int]$TimeoutSeconds = 600)
$ErrorActionPreference = 'Stop'
$jar = $env:AML_TLA_JAR
$repo = Split-Path $PSScriptRoot
$sources = @{
    SearchRuns = 'src/Aml.Infra/Jobs', 'src/Aml.Services/Jobs', 'src/Aml.Services/Cases/CaseJobs', 'src/Aml.Services/Search', 'src/Aml.Infra/Search/Persistence', 'src/Aml.Infra/PublicTextReading/Persistence',
        'src/Aml.Infra/Persistence/Sql', 'harness/models/SearchRuns.tla', 'harness/check-models.ps1'
    DocumentMarkers = 'src/Aml.Infra/PublicTextReading/GoogleCloud/Documents', 'src/Aml.Services/PublicTextReading/Documents', 'src/Aml.Platform/PublicTextReading',
        'harness/models/DocumentMarkers.tla', 'harness/check-models.ps1'
}

function Test-Changed([string]$name) {
    $gone = $sources[$name] | Where-Object { -not (Test-Path (Join-Path $repo $_)) }
    if ($gone) { throw "The model $name names a path that is gone: $($gone -join ', ')" }
    $changed = git -C $repo diff --name-only $Since -- $sources[$name]
    if ($LASTEXITCODE -ne 0) { throw "git diff against $Since failed." }
    return [bool]$changed
}

if ($Since) { $Model = @($Model | Where-Object { Test-Changed $_ }) }
if (-not $Model) { Write-Output "No model's sources changed since $Since."; exit 0 }
if (-not $jar -or -not (Test-Path $jar)) { throw "Name tla2tools.jar with AML_TLA_JAR (https://github.com/tlaplus/tlaplus/releases) to check $($Model -join ', ')." }

$worlds = @(
    @{ Name = 'one-run'; Runs = '1'; Queries = 2; Lost = 1; Inputs = 1; Reruns = 1; SaveEach = 'TRUE'; Gap = 'FALSE'; Guarded = 'TRUE'; Ends = $true; Breaks = '' },
    @{ Name = 'two-runs'; Runs = '1, 2'; Queries = 1; Lost = 1; Inputs = 0; Reruns = 0; SaveEach = 'TRUE'; Gap = 'TRUE'; Guarded = 'TRUE'; Breaks = '' },
    @{ Name = 'paused-past-the-lease'; Runs = '1'; Queries = 1; Lost = 2; Inputs = 1; Reruns = 1; SaveEach = 'TRUE'; Gap = 'TRUE'; Guarded = 'TRUE'; Breaks = '' },
    @{ Name = 'source-fails'; Runs = '1'; Queries = 2; Lost = 1; Inputs = 0; Reruns = 0; SaveEach = 'TRUE'; Gap = 'FALSE'; Guarded = 'TRUE'; SourceFails = 'TRUE'; Ends = $true; Breaks = '' },
    @{ Name = 'source-fails-on-a-new-input'; Runs = '1'; Queries = 1; Lost = 2; Inputs = 1; Reruns = 1; SaveEach = 'TRUE'; Gap = 'TRUE'; Guarded = 'TRUE'; SourceFails = 'TRUE'; Breaks = '' },
    @{ Name = 'fault-stored-once-all-are-asked'; Runs = '1'; Queries = 2; Lost = 0; Inputs = 0; Reruns = 0; SaveEach = 'FALSE'; Gap = 'FALSE'; Guarded = 'FALSE'; Breaks = 'NoRepeatedAsk' },
    @{ Name = 'fault-unguarded-save'; Runs = '1'; Queries = 1; Lost = 1; Inputs = 0; Reruns = 0; SaveEach = 'TRUE'; Gap = 'TRUE'; Guarded = 'FALSE'; Breaks = 'CompletedStays|NoRunBehindAnEndedJob|SucceededIsCompleted|RunNamesItsRevision' },
    @{ Name = 'fault-nothing-written-after-an-announced-write'; Runs = '1, 2'; Queries = 1; Lost = 1; Inputs = 0; Reruns = 0; SaveEach = 'TRUE'; Gap = 'TRUE'; Guarded = 'TRUE'; Announces = 'FALSE'; Breaks = 'RunNamesItsRevision' },
    @{ Name = 'fault-wait-without-bound'; Runs = '1'; Queries = 1; Lost = 0; Inputs = 0; Reruns = 0; SaveEach = 'TRUE'; Gap = 'FALSE'; Guarded = 'TRUE'; SourceFails = 'TRUE'; Bounded = 'FALSE'; Ends = $true; Breaks = 'EveryRunEnds|properties' }
) | ForEach-Object {
    $_ + @{ Model = 'SearchRuns'; Config = @"
SPECIFICATION Spec
CONSTANTS Runs = {$($_.Runs)} Queries = $($_.Queries) Pages = {1} MaxAttempts = 2 MaxLost = $($_.Lost) MaxFails = 1 MaxInputs = $($_.Inputs) MaxReruns = $($_.Reruns)
 SaveEach = $($_.SaveEach) GapInWrite = $($_.Gap) GuardedSave = $($_.Guarded) Announces = $(if ($_.Announces) { $_.Announces } else { 'TRUE' })
 SourceFails = $(if ($_.SourceFails) { $_.SourceFails } else { 'FALSE' }) MaxWaits = 1 Bounded = $(if ($_.Bounded) { $_.Bounded } else { 'TRUE' })
INVARIANTS NoRepeatedAsk OneRevisionPerRun RunNamesItsRevision TheCaseSaysWhatWasUnread NoRunBehindAnEndedJob SucceededIsCompleted NoPageBehindAnEndedJob
PROPERTIES CompletedStays $(if ($_.Ends) { 'EveryRunEnds' })
CHECK_DEADLOCK FALSE
"@ }
}

$documentWorlds = @(
    @{ Name = 'submit-sweep-task'; Specs = 'SubmitSweepTask'; Faults = 1; Breaks = '' },
    @{ Name = 'two-submits-task'; Specs = 'TwoSubmitsTask'; Breaks = '' },
    @{ Name = 'two-submits-sweep'; Specs = 'TwoSubmitsSweep'; Breaks = '' },
    @{ Name = 'keep-task'; Specs = 'KeepTask'; Faults = 1; Breaks = '' },
    @{ Name = 'keep-sweep'; Specs = 'KeepSweep'; Faults = 1; Breaks = '' },
    @{ Name = 'keep-task-lost-answer'; Specs = 'KeepTask'; Lost = 1; Breaks = '' },
    @{ Name = 'bound-task'; Specs = 'BoundTask';Breaks = '' },
    @{ Name = 'bound-sweep'; Specs = 'BoundSweep';Breaks = '' },
    @{ Name = 'marker-over-sweep'; Specs = 'MarkerOverSweep'; Ends = $true; Breaks = '' },
    @{ Name = 'fault-no-document-no-marker'; Specs = 'SubmitSweepTask'; Abandoned = 0; Off = 'Remark'; Breaks = 'Listed' },
    @{ Name = 'fault-delete-by-name'; Specs = 'KeepTask'; Off = 'GenDelete'; Breaks = 'Listed' },
    @{ Name = 'fault-no-naming'; Specs = 'MarkerOverSweep'; Off = 'Naming'; Ends = $true; Breaks = 'PendingEnds|properties' }
) | ForEach-Object {
    $w = @{ Faults = 0; Lost = 0; Abandoned = 1; Off = ''; Ends = $false }
    foreach ($key in $_.Keys) { $w[$key] = $_[$key] }
    $parts = 'Remark', 'Naming', 'GenDelete' | ForEach-Object { "$_ = $(if ($w.Off -eq $_) { 'FALSE' } else { 'TRUE' })" }
    $w + @{ Model = 'DocumentMarkers'; Config = @"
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
    foreach ($w in @($worlds) + @($documentWorlds) | Where-Object { $_.Model -in $Model }) {
        $w.Config | Set-Content -Encoding ascii (Join-Path $work "$($w.Name).cfg")
        $out = Join-Path $work "$($w.Name).out"
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $tlc = Start-Process java -NoNewWindow -PassThru -WorkingDirectory $work -RedirectStandardOutput $out -RedirectStandardError "$out.err" -ArgumentList `
            '-XX:+UseParallelGC', '-cp', "`"$((Resolve-Path $jar).Path)`"", 'tlc2.TLC', '-workers', 'auto', '-config', "$($w.Name).cfg", "$($w.Model).tla"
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
