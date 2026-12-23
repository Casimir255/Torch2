<#
.SYNOPSIS
    Tells a Discord channel about a run of the Build workflow: a release, a failure or, when wanted, a passing build.

.DESCRIPTION
    Uses the standard GITHUB_* variables and these:

      DISCORD_WEBHOOK_URL   Where to post (a secret). Nothing is posted when it is empty.
      DISCORD_USERNAME, DISCORD_AVATAR_URL   Optional, instead of the name and picture that the webhook has in Discord.
      NOTIFY_BUILDS         "true" to post passing builds too.
      BUILD_RESULT, RELEASE_RESULT   The results of those jobs.
      VERSION               The version that was built.
      BEFORE_SHA            The branch's last commit before the push.
      GITHUB_TOKEN          To look up authors, failed steps and the release's files.

    A message that can't be sent is only a warning, because the build itself went well or badly regardless.
#>
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
# Git writes UTF-8.
try { [Console]::OutputEncoding = [Text.Encoding]::UTF8 } catch { }

if (-not $env:DISCORD_WEBHOOK_URL) { 'The secret DISCORD_WEBHOOK_URL is not set, so nothing is posted.'; exit 0 }

$kind = if ($env:RELEASE_RESULT -eq 'success') { 'released' }
    elseif ($env:RELEASE_RESULT -eq 'failure') { 'release failed' }
    elseif ($env:BUILD_RESULT -eq 'failure') { 'build failed' }
    elseif ($env:BUILD_RESULT -eq 'success' -and $env:NOTIFY_BUILDS -eq 'true') { 'build passed' }
if (-not $kind) { "Nothing to post (build: $env:BUILD_RESULT, release: $env:RELEASE_RESULT)."; exit 0 }

$repository = "$env:GITHUB_SERVER_URL/$env:GITHUB_REPOSITORY"
$run = "$repository/actions/runs/$env:GITHUB_RUN_ID"
$ref = $env:GITHUB_REF_NAME

# Details are nice to have. The message is posted without the ones that can't be read.
function Get-FromGitHub([string] $Path) {
    try {
        Invoke-RestMethod "$env:GITHUB_API_URL/repos/$env:GITHUB_REPOSITORY/$Path" -Headers @{ Authorization = "Bearer $env:GITHUB_TOKEN"; Accept = 'application/vnd.github+json' }
    } catch { Write-Host "Could not read ${Path}: $($_.Exception.Message)" }
}

# Git's notices on the error stream would otherwise end the script.
function Invoke-Git {
    $ErrorActionPreference = 'Continue'
    & git @args 2>$null
}

function Get-Changes {
    $from = $null
    if ($env:GITHUB_REF_TYPE -eq 'tag') {
        # A full release has everything since the last full release, whatever its pre-releases had.
        $from = Invoke-Git tag --list 'v*' --merged "$env:GITHUB_SHA^" --sort=-v:refname | Where-Object { $ref.Contains('-') -or -not $_.Contains('-') } | Select-Object -First 1
    } elseif ($env:BEFORE_SHA -and $env:BEFORE_SHA -notmatch '^0+$' -and (Invoke-Git cat-file -t $env:BEFORE_SHA) -eq 'commit') {
        $from = $env:BEFORE_SHA
    }

    $max = if ($from -or $kind -eq 'released') { 10 } else { 1 }
    $range = if ($from) { "$from..$env:GITHUB_SHA" } else { $env:GITHUB_SHA }
    $lines = foreach ($line in Invoke-Git log --no-merges "--max-count=$max" '--format=%H %s' $range) {
        $sha, $subject = $line -split ' ', 2
        if ($subject.Length -gt 90) { $subject = $subject.Substring(0, 87) + '...' }
        $subject = $subject -replace '([\\*_`~|>\[\]])', '\$1'
        # Never the name from the commit, which can be somebody's real name.
        $login = (Get-FromGitHub "commits/$sha").author.login
        "[``$($sha.Substring(0, 7))``]($repository/commit/$sha) $subject" + $(if ($login) { " - [$login]($env:GITHUB_SERVER_URL/$login)" })
    }
    $more = if ($from) { [int](Invoke-Git rev-list --count --no-merges $range) - $max } else { 0 }
    if ($more -gt 0) { $lines = @($lines) + "...and $more more" }
    $lines -join "`n"
}

try {
    $title = "Torch2 $env:VERSION"
    $link = $run
    $fields = @()
    $log = "[Open the log]($run)"
    switch ($kind) {
        'released' {
            $title += if ($ref.Contains('-')) { ' released (pre-release)' } else { ' released' }
            $link = "$repository/releases/tag/$ref"
            $color = 0x2ECC71
            $description = Get-Changes
            $files = (Get-FromGitHub "releases/tags/$ref").assets | ForEach-Object { '[{0}]({1}) {2:N1} MB' -f $_.name, $_.browser_download_url, ($_.size / 1MB) }
            if ($files) { $fields += @{ name = 'Downloads'; value = $files -join "`n" } }
        }
        'build passed' {
            $title += ' build passed'
            $color = 0x3498DB
            $description = Get-Changes
        }
        default {
            $title = "$("Torch2 $env:VERSION".Trim()) $kind"
            $color = 0xE74C3C
            $description = "$(Get-Changes)`n`n$log"
            $failed = (Get-FromGitHub "actions/runs/$env:GITHUB_RUN_ID/jobs").jobs | Where-Object conclusion -eq 'failure' | ForEach-Object {
                "[$($_.name)]($($_.html_url)): " + (($_.steps | Where-Object conclusion -eq 'failure').name -join ', ')
            }
            if ($failed) { $fields += @{ name = 'Failed'; value = $failed -join "`n" } }
        }
    }

    $started = (Get-FromGitHub "actions/runs/$env:GITHUB_RUN_ID").run_started_at
    if ($started) {
        $time = [DateTime]::UtcNow - ([DateTime]$started).ToUniversalTime()
        $fields += @{ name = 'Duration'; value = '{0}m {1}s' -f [Math]::Floor($time.TotalMinutes), $time.Seconds }
    }

    $trigger = if ($env:GITHUB_EVENT_NAME -eq 'workflow_dispatch') { 'started by hand' } else { $env:GITHUB_EVENT_NAME }
    $person = "$env:GITHUB_SERVER_URL/$env:GITHUB_ACTOR"
    $message = @{
        allowed_mentions = @{ parse = @() }
        embeds = @(@{
            author = @{ name = $env:GITHUB_ACTOR; url = $person; icon_url = "$person.png?size=64" }
            title = $title
            url = $link
            color = $color
            description = $description
            fields = $fields
            footer = @{ text = "$ref @ $($env:GITHUB_SHA.Substring(0, 7)) | $trigger" }
            timestamp = [DateTime]::UtcNow.ToString('o')
        })
    }
    if ($env:DISCORD_USERNAME) { $message.username = $env:DISCORD_USERNAME }
    if ($env:DISCORD_AVATAR_URL) { $message.avatar_url = $env:DISCORD_AVATAR_URL }

    $body = [Text.Encoding]::UTF8.GetBytes(($message | ConvertTo-Json -Depth 6))
    Invoke-RestMethod $env:DISCORD_WEBHOOK_URL -Method Post -ContentType 'application/json; charset=utf-8' -Body $body | Out-Null
    "Posted '$title' to Discord."
} catch {
    "::warning::Could not post to Discord: $($_.Exception.Message)"
}
exit 0
