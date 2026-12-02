<#
.SYNOPSIS
  把上游 Diorser/LiteMonitor 的更新同步到本地 fork。

.DESCRIPTION
  默认只 fetch 并把上游分支合并到当前分支，不推送。确认构建与冒烟通过后，
  再加 -Push 推送到自己的 fork（origin）。

.EXAMPLE
  .\scripts\sync-upstream.ps1
  只同步、不推送。

.EXAMPLE
  .\scripts\sync-upstream.ps1 -Push
  同步并推送到 origin。
#>
[CmdletBinding()]
param(
    [string]$UpstreamUrl = 'https://github.com/Diorser/LiteMonitor.git',
    [string]$UpstreamName = 'upstream',
    [string]$UpstreamBranch = 'master',
    [switch]$Push
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

$dirty = @(git status --porcelain)
if ($dirty.Count -gt 0) {
    Write-Host '工作区有未提交改动，先提交或暂存后再同步。'
    exit 1
}

function Invoke-Git {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
    & git @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "git $($Arguments -join ' ') 失败（exit $LASTEXITCODE），请检查工作区状态后重试。"
    }
}

$remotes = @(git remote)
if ($remotes -notcontains $UpstreamName) {
    Write-Host "添加上游远端 $UpstreamName -> $UpstreamUrl"
    Invoke-Git remote add $UpstreamName $UpstreamUrl
}

$currentBranch = (git rev-parse --abbrev-ref HEAD).Trim()
Write-Host "当前分支：$currentBranch"

# 只取上游目标分支（全分支 fetch 在慢网络下会挂很久）
Invoke-Git fetch $UpstreamName ("{0}:refs/remotes/{1}/{0}" -f $UpstreamBranch, $UpstreamName)

$behind = [int](git rev-list --count "HEAD..$UpstreamName/$UpstreamBranch")
$ahead = [int](git rev-list --count "$UpstreamName/$UpstreamBranch..HEAD")
Write-Host "相对 $UpstreamName/$UpstreamBranch：落后 $behind 个提交，领先 $ahead 个提交"

if ($behind -eq 0) {
    Write-Host '已是最新，无需合并。'
    exit 0
}

if ($ahead -gt 0) {
    Write-Host "本地有 $ahead 个提交，合并将产生合并提交。"
}

Invoke-Git merge --no-ff "$UpstreamName/$UpstreamBranch" -m "merge: 同步上游 $UpstreamName/$UpstreamBranch"

if ($Push) {
    Invoke-Git push origin $currentBranch
    Write-Host '已推送到 origin。'
} else {
    Write-Host "已合并但未推送。确认构建与冒烟通过后执行：git push origin $currentBranch"
}
