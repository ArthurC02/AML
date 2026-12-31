param(
  [string]$BankUrl = 'http://127.0.0.1:8080',
  [string]$PlatformUrl = '',
  [switch]$Compose,
  [switch]$SkipDegradation,
  [switch]$ExpectUnreadOnly,
  [int]$TimeoutSeconds = 90
)
$ErrorActionPreference = 'Stop'

$BankUrl = $BankUrl.TrimEnd('/')
$PlatformUrl = $PlatformUrl.TrimEnd('/')
$repo = Split-Path -Parent $PSScriptRoot
$composeFile = Join-Path $repo 'deploy/compose.yaml'
$projectName = 'aml-split-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$script:failures = 0

function Write-Pass([string]$Message) { Write-Host "OK   $Message" -ForegroundColor Green }
function Write-Fail([string]$Message) { Write-Host "FAIL $Message" -ForegroundColor Red; $script:failures++ }

function Report-Port8080 {
  try {
    $listeners = @(Get-NetTCPConnection -LocalPort 8080 -State Listen -ErrorAction SilentlyContinue)
    if ($listeners.Count -eq 0) { Write-Host 'INFO port 8080 before start: free (no listener)' }
    else {
      $pids = ($listeners | Select-Object -ExpandProperty OwningProcess -Unique) -join ','
      Write-Host "INFO port 8080 before start: listening (PID $pids)"
    }
  } catch {
    Write-Host 'INFO port 8080 before start: unable to query'
  }
}

function Wait-HttpOk([string]$Url, [int]$Seconds) {
  $deadline = (Get-Date).AddSeconds($Seconds)
  while ((Get-Date) -lt $deadline) {
    try {
      $resp = Invoke-WebRequest -Uri $Url -Method Get -UseBasicParsing -TimeoutSec 5
      if ([int]$resp.StatusCode -eq 200) { return $true }
    } catch { }
    Start-Sleep -Seconds 2
  }
  return $false
}

function Invoke-ComposePlatform([string]$BashScript) {
  $out = & docker compose -p $projectName -f $composeFile exec -T platform bash -c $BashScript 2>&1
  return @{ Code = $LASTEXITCODE; Text = ($out -join "`n") }
}

function Test-PlatformHealth {
  if ($PlatformUrl) {
    if (Wait-HttpOk "$PlatformUrl/health" 15) { Write-Pass "platform /health 200 ($PlatformUrl)" }
    else { Write-Fail "platform /health not 200 ($PlatformUrl)" }
    return
  }
  if (-not $Compose) {
    Write-Host 'SKIP platform /health (neither -PlatformUrl nor -Compose specified)'
    return
  }
  $cmd = "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n' >&3 && head -n 1 <&3"
  $r = Invoke-ComposePlatform $cmd
  if ($r.Code -eq 0 -and $r.Text -match ' 200 ') { Write-Pass "platform /health 200 (compose project $projectName)" }
  else { Write-Fail "platform /health failed: $($r.Text)" }
}

function Test-PlatformStream {
  $body = '{"urls":["http://127.0.0.1/blocked"],"waitSeconds":0}'
  if ($PlatformUrl) {
    try {
      $bytes = [Text.Encoding]::UTF8.GetBytes($body)
      $resp = Invoke-WebRequest -Uri "$PlatformUrl/v1/documents" -Method Post -Body $bytes -ContentType 'application/json; charset=utf-8' -UseBasicParsing -TimeoutSec 30
      $ct = [string]$resp.Headers['Content-Type']
      if ([int]$resp.StatusCode -eq 200 -and $ct -match 'application/x-ndjson' -and $resp.Content -match '"end":true') {
        Write-Pass 'platform POST /v1/documents NDJSON stream ended cleanly'
      } else {
        Write-Fail "platform NDJSON stream unexpected status=$($resp.StatusCode) contentType=$ct"
      }
    } catch {
      Write-Fail "platform POST /v1/documents failed: $($_.Exception.Message)"
    }
    return
  }
  if (-not $Compose) {
    Write-Host 'SKIP platform NDJSON stream (neither -PlatformUrl nor -Compose specified)'
    return
  }
  $len = [Text.Encoding]::UTF8.GetByteCount($body)
  $b64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($body))
  $cmd = "BODY=`$(printf '%s' '$b64' | base64 -d); exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'POST /v1/documents HTTP/1.1\r\nHost: localhost\r\nContent-Type: application/json\r\nContent-Length: $len\r\nConnection: close\r\n\r\n%s' `"`$BODY`" >&3 && cat <&3"
  $r = Invoke-ComposePlatform $cmd
  if ($r.Code -eq 0 -and $r.Text -match ' 200 ' -and $r.Text -match 'application/x-ndjson' -and $r.Text -match '"end":true') {
    Write-Pass "platform POST /v1/documents NDJSON stream ended cleanly (compose project $projectName)"
  } else {
    Write-Fail "platform NDJSON stream failed: $($r.Text)"
  }
}

function New-SyntheticCaseJson([string]$Tag) {
  $name = '張文華'
  $bg = "基本資料`n客戶號碼`nC1234567`n性別`n男`n稅號/統一編號`n-`n客戶名稱`n-`n出生日期`n1980/5/20`n證件種類`n身分證統一編號`n國籍 1`nTaiwan`n發照地`n-`n本地名稱`n$name`n證件號碼`n-`n國籍 2`n-`n詳細資料`n客戶類型`n個人`n職業`n服務業(7)`n"
  $contact = "永久地址(國家)`n地址`n臺北市中正區範例路1號`n國家`nTaiwan`n"
  $table = "編號`t被偵測到的名字`t資料類別`t關聯方參考號碼`t資料來源`t是否符合名單？`n1`t$name`t客戶`t-`t客戶名稱`t-`n`n疑似符合的名單資料`n編號`t姓名/名稱`t相似度分數`tSDN禁制類別`t名單資料編號`t是否符合名單？`t理由`tIs RCA?`tName Property`n全不符合`t全符合`tPEP`t黑名單`t負面新聞`n1`t$name`t100`tDJ PRIMARY`t701`t-`t-`t-`t不是`t`t`t`n"
  $profile = "Profile_ID:`t701`n記錄類型:`tPerson`n性別:`tMale`n已故?:`tFalse`n狀態:`tActive`n關鍵字:`tFraud`n主要名稱:`n編號`t名字`t姓`nOSN`t$name`n國家資料:`n編號`t類型`t國家`n1`tCitizenship`tTaiwan`n日期:`n編號`t類型`t日期`n1`tDate of Birth`t1980/5/20`n類別:`n編號`t描述1`t描述2`n1`tSpecial Interest Person (SIP)`tFraud`n"
  $news = "範例報`n100 字`n範例標題`n2026年5月20日`n範例報`n檢方今日起訴${name}。本案代號$Tag。`n"

  $payload = @{
    subjectRef = "verify-split-$Tag"
    triggerEventId = "evt-$Tag-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
    files = @{
      '客戶-背景資料.txt' = $bg
      '客戶-聯絡資料.txt' = $contact
      '案件資訊.txt' = $table
      '名單資料_701.txt' = $profile
      '新聞資訊1_701.txt' = $news
    }
  }
  return ($payload | ConvertTo-Json -Depth 5)
}

function Test-CaseSubmission([string]$Tag, [int]$WaitSeconds, [switch]$ExpectUnread) {
  $json = New-SyntheticCaseJson $Tag
  $bytes = [Text.Encoding]::UTF8.GetBytes($json)
  try {
    $created = Invoke-WebRequest -Uri "$BankUrl/api/v1/cases" -Method Post -Body $bytes -ContentType 'application/json; charset=utf-8' -UseBasicParsing -TimeoutSec 30
  } catch {
    Write-Fail "bank POST /api/v1/cases ($Tag) failed: $($_.Exception.Message)"
    return
  }
  $code = [int]$created.StatusCode
  if ($code -ne 200 -and $code -ne 201 -and $code -ne 202) {
    Write-Fail "bank POST /api/v1/cases ($Tag) returned HTTP $code"
    return
  }
  $caseId = ($created.Content | ConvertFrom-Json).caseId
  if (-not $caseId) {
    Write-Fail "bank POST /api/v1/cases ($Tag) returned no caseId"
    return
  }
  $deadline = (Get-Date).AddSeconds($WaitSeconds)
  $lastBody = ''
  while ((Get-Date) -lt $deadline) {
    $resp = Invoke-WebRequest -Uri "$BankUrl/api/v1/cases/$caseId" -Method Get -UseBasicParsing -TimeoutSec 15
    if ([int]$resp.StatusCode -ne 200) {
      Write-Fail "bank GET /api/v1/cases/$caseId ($Tag) returned HTTP $($resp.StatusCode)"
      return
    }
    $lastBody = $resp.Content
    $state = $lastBody | ConvertFrom-Json
    $record = if ($state.case) { $state.case } else { $state }
    if ($record.currentRevision -ge 1) {
      $digests = @($state.effective.explanation.alerts | ForEach-Object { $_.newsDigests } | Where-Object { $_ -ne $null })
      if ($digests.Count -eq 0) {
        Write-Fail "bank Case $caseId ($Tag) has no newsDigests (news article was not evaluated)"
        return
      }
      $notReadValues = @($digests | ForEach-Object { $_.notRead } | Where-Object { -not [string]::IsNullOrEmpty($_) })
      if ($ExpectUnread) {
        if ($notReadValues.Count -gt 0) {
          Write-Pass "bank Case $caseId ($Tag) recorded unread news (notRead=$($notReadValues -join ','), status=$($record.status), revision=$($record.currentRevision))"
        } else {
          Write-Fail "bank Case $caseId ($Tag) reported news as READ when platform was expected unavailable"
        }
      } else {
        if ($notReadValues.Count -eq 0) {
          Write-Pass "bank Case $caseId ($Tag) read attached news via platform (status=$($record.status), revision=$($record.currentRevision))"
        } else {
          Write-Fail "bank Case $caseId ($Tag) left news unread in normal run (notRead=$($notReadValues -join ','))"
        }
      }
      return
    }
    Start-Sleep -Seconds 2
  }
  Write-Fail "bank Case $caseId ($Tag) did not write revision 1 within ${WaitSeconds}s; last=$lastBody"
  if ($Compose) {
    Write-Host '--- bank container logs (tail 30) ---'
    & docker compose -p $projectName -f $composeFile logs --tail 30 bank
  }
}

$startedCompose = $false
try {
  Report-Port8080
  if ($Compose) {
    & docker info *> $null
    if ($LASTEXITCODE -ne 0) {
      Write-Fail 'Docker daemon is not running or docker is unavailable'
      exit 1
    }
    Write-Host "Starting compose project $projectName from $composeFile ..."
    $startedCompose = $true
    & docker compose -p $projectName -f $composeFile up -d --build
    if ($LASTEXITCODE -ne 0) {
      Write-Fail 'docker compose up -d --build failed'
      exit 1
    }
  }

  if (Wait-HttpOk "$BankUrl/health" $TimeoutSeconds) { Write-Pass "bank /health 200 ($BankUrl)" }
  else { Write-Fail "bank /health not 200 within ${TimeoutSeconds}s ($BankUrl)"; exit 1 }

  if ($ExpectUnreadOnly) {
    Test-CaseSubmission 'expect-unread' $TimeoutSeconds -ExpectUnread
  } else {
    Test-PlatformHealth
    Test-PlatformStream
    Test-CaseSubmission 'normal' $TimeoutSeconds

    if ($Compose -and -not $SkipDegradation) {
      Write-Host "Stopping platform container in project $projectName to test graceful degradation ..."
      & docker compose -p $projectName -f $composeFile stop platform
      if ($LASTEXITCODE -ne 0) { Write-Fail 'docker compose stop platform failed' }
      else {
        if (Wait-HttpOk "$BankUrl/health" 15) { Write-Pass 'bank /health stays 200 with platform stopped' }
        else { Write-Fail 'bank /health failed when platform stopped' }
        Test-CaseSubmission 'degraded' 60 -ExpectUnread
      }
    }
  }
} finally {
  if ($startedCompose) {
    Write-Host "Tearing down compose project $projectName (containers and volumes) ..."
    & docker compose -p $projectName -f $composeFile down -v --rmi local
  }
}

Write-Host "failures: $script:failures"
if ($script:failures -ne 0) { exit 1 }
exit 0
