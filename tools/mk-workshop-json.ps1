# Rebuild workshop\workshop.json from description.txt + changenote.txt + title.txt.
# ASCII-only script on purpose: Windows PowerShell 5.1 reads a BOM-less .ps1 as ANSI.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$jsonPath = Join-Path $root 'workshop\workshop.json'
$descPath = Join-Path $root 'workshop\description.txt'
$notePath = Join-Path $root 'workshop\changenote.txt'
$titlePath = Join-Path $root 'workshop\title.txt'

function Read-Clean([string]$path) {
    $t = [System.IO.File]::ReadAllText($path)
    $t = $t -replace "`r`n", "`n"
    $t = $t -replace "`r", "`n"
    return $t.Trim()
}

function Esc([string]$s) {
    $s = $s.Replace('\', '\\')
    $s = $s.Replace('"', '\"')
    $s = $s.Replace("`r", '')
    $s = $s.Replace("`n", '\n')
    $s = $s.Replace("`t", '\t')
    return $s
}

$title = Read-Clean $titlePath
$desc = Read-Clean $descPath
$note = Read-Clean $notePath

# Steam hard limits (ISteamUGC::SetItemDescription = 8000 BYTES, UTF-8).
# 2026-12-25: the upload failed with k_EResultInvalidParam after CommittingChanges because
# description.txt had grown to 8063 bytes (the v0.2.1614 credits edit pushed it over).
# The change note is pushed as-is and was accepted at 110 KB, so only the description is checked.
$descBytes = [System.Text.Encoding]::UTF8.GetByteCount($desc)
if ($descBytes -gt 8000) {
    Write-Host ("description.txt = {0} bytes > Steam's 8000-byte limit -> workshop upload WILL fail with k_EResultInvalidParam" -f $descBytes) -ForegroundColor Red
    Write-Host "  trim description.txt (Chinese/emoji = 3 bytes each) and re-run this script." -ForegroundColor Yellow
    exit 1
}
Write-Host ("description.txt = {0} bytes (limit 8000)" -f $descBytes)

# v0.2.1698 (user 2026-12-26): the change note is NOT a per-version log any more.
# The user uploads with dozens of intermediate versions in between, so a
# "one entry per version" note grows to 100+ KB and the Steam page then shows
# only fragmentary text. Rule: ONE condensed block per upload, <= 4000 bytes UTF-8
# (about 1300 Chinese characters). Per-version details go to
# docs/plans/changenote-full-archive.md and the git history instead.
$noteBytes = [System.Text.Encoding]::UTF8.GetByteCount($note)
if ($noteBytes -gt 8000) {
    Write-Host ("changenote.txt = {0} bytes -> way over the 4000-byte style cap (Steam page shows it truncated)" -f $noteBytes) -ForegroundColor Red
    Write-Host "  rewrite it as ONE condensed block per upload (see docs/plans/workshop-upload-charbosses.md) and re-run." -ForegroundColor Yellow
    exit 1
}
if ($noteBytes -gt 4000) {
    Write-Host ("changenote.txt = {0} bytes > the 4000-byte style cap -> please condense it" -f $noteBytes) -ForegroundColor Yellow
} else {
    Write-Host ("changenote.txt = {0} bytes (cap 4000) OK" -f $noteBytes)
}

# Only the keys that MUST be machine-controlled live here: title / description /
# changeNote / dependencies.
#
# Deliberately NOT emitted (verified in sts2-mod-uploader-main/src/UploadCommand.cs):
#   visibility         - SetItemVisibility runs unless the key is null; a stale
#                        "private" would flip a published item back to private.
#   tags               - SetItemTags runs whenever tags != null; an empty array
#                        WIPES whatever tags were chosen on the workshop page.
#   contentDescriptors - reconciled against the item (empty array removes them).
# Leaving the keys out = null = the uploader leaves the item's page settings alone,
# so manual edits on steamcommunity.com survive every future upload.
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('{')
$lines.Add('  "title": "' + (Esc $title) + '",')
$lines.Add('  "description": "' + (Esc $desc) + '",')
$lines.Add('  "changeNote": "' + (Esc $note) + '",')
# dependencies is emitted as an EMPTY array on purpose (2026-12-11): BaseLib is now an
# optional integration, so the published item must stop requiring it. The uploader only
# reconciles Required Items when the key is present (an omitted key = "leave as is"),
# so an empty array is what actually removes the old BaseLib entry from the page.
$lines.Add('  "dependencies": []')
$lines.Add('}')
$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($jsonPath, (($lines -join "`n") + "`n"), $utf8)

function Show([string]$label, [string]$v) {
    $head = $v.Substring(0, [Math]::Min(24, $v.Length)).Replace("`n", '<LF>')
    $tail = $v.Substring([Math]::Max(0, $v.Length - 24)).Replace("`n", '<LF>')
    Write-Host ("{0}: len={1} head=[{2}] tail=[{3}]" -f $label, $v.Length, $head, $tail)
}

$check = [System.IO.File]::ReadAllText($jsonPath) | ConvertFrom-Json
Show 'title ' $check.title
Show 'desc  ' $check.description
Show 'note  ' $check.changeNote
Write-Host ("deps=" + ($check.dependencies -join ',') + " ; visibility=" + $(if ($null -eq $check.visibility) { '<omitted>' } else { $check.visibility }) + " ; tags=" + $(if ($null -eq $check.tags) { '<omitted>' } else { $check.tags.Count }))
$raw = [System.IO.File]::ReadAllText($jsonPath)
Write-Host ("raw file length = " + $raw.Length + " ; Bilibili lines = " + (($raw -split "\\n") | Select-String -Pattern 'Bilibili').Count)
