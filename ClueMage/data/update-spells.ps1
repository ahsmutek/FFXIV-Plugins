# Rebuilds spells.json from FFXIV Collect's spell list (https://ffxivcollect.com, MIT). Run with Windows PowerShell after a
# patch adds spells, and check the lines it couldn't read; the plugin itself never goes online.
$ErrorActionPreference = 'Stop'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$spells = (Invoke-RestMethod 'https://ffxivcollect.com/api/spells').results | Sort-Object order

# Duty Finder names where FFXIV Collect writes them differently.
$dutyNames = @{
    'The Whorleater' = 'The Whorleater (Hard)'
    'Thok ast Thok'  = 'Thok ast Thok (Hard)'
}

function Add-Note($source, [string]$note) {
    $source.note = if ($source.Contains('note')) { "$($source.note); $note" } else { $note }
}

# Splits "Abalathian Wamoura (Heals Allies)" into the enemy and a note.
function Split-Enemy([string]$text, $source) {
    if ($text -match '^(?<name>.+?) \((?<note>[^)]+)\)$') {
        $source.enemy = $Matches.name
        Add-Note $source $Matches.note
    } else {
        $source.enemy = $text
    }
}

# "The Burn (leave one head alive)" is the Burn with a tip; "(Hard)" and the like are part of the name.
function Set-Duty([string]$text, $source) {
    if ($text -match '^(?<name>.+?) \((?<note>[^)]+)\)$' -and $Matches.note -notmatch '^(Hard|Extreme|Savage|Unreal|Ultimate)$') {
        $text = $Matches.name
        Add-Note $source $Matches.note
    }
    $text = $text -replace '^(.+) T(\d+)$', '$1 - Turn $2'
    $source.duty = if ($dutyNames.ContainsKey($text)) { $dutyNames[$text] } else { $text }
}

function Convert-Source([string]$type, [string]$text) {
    $text = $text.Trim()
    $source = [ordered]@{}
    switch ($type) {
        'Blue Mage' {
            if ($text -match '^(?<who>.+?) - (?<place>.+?) \((?<x>[\d.]+), ?(?<y>[\d.]+)\)$') {
                $source.kind = 'openWorld'
                Split-Enemy $Matches.who $source
                $source.place = $Matches.place
                $source.coord = @([double]$Matches.x, [double]$Matches.y)
            } elseif ($text -match '^(?<who>.+?) - (The )?Masked Carnivale (?<stages>#\d+( & #\d+)*)$') {
                $source.kind = 'carnivale'
                Split-Enemy $Matches.who $source
                $source.stages = @([regex]::Matches($Matches.stages, '\d+') | ForEach-Object { [int]$_.Value })
            } elseif ($text -match '^Complete \d+ stages') {
                $source.kind = 'carnivale'
                $source.note = $text.TrimEnd('.')
            } elseif ($text -match '^(?<requirement>.+?) - Whalaqee Totem$') {
                $source.kind = 'totem'
                $source.note = $Matches.requirement
            }
        }
        { $_ -in 'Dungeon', 'Trial', 'Raid' } {
            if ($text -match '^(?<who>.+?) - (?<duty>.+)$') {
                $source.kind = $type.ToLowerInvariant()
                $duty = $Matches.duty
                Split-Enemy $Matches.who $source
                Set-Duty $duty $source
            }
        }
        'Hunts' {
            if ($text -match '^(?<who>.+?) \((?<rank>\w+) Rank\) - (?<place>.+)$') {
                $source.kind = 'hunt'
                $source.enemy = $Matches.who
                $source.rank = $Matches.rank
                $source.place = $Matches.place
            }
        }
        'Quest' {
            $source.kind = 'quest'
            $source.note = $text
        }
    }
    if (-not $source.Contains('kind')) {
        Write-Warning "Couldn't read #$number [$type] $text; kept as text."
        $source.kind = 'other'
        $source.note = "$type`: $text"
    }
    $source
}

$lines = foreach ($spell in $spells) {
    $number = $spell.order
    $sources = @($spell.sources | ForEach-Object { Convert-Source $_.type $_.text })
    $json = [ordered]@{ number = $number; sources = $sources } | ConvertTo-Json -Depth 5 -Compress
    # Windows PowerShell escapes these, which is valid but hard to read in diffs.
    '  ' + [regex]::Replace($json, '\\u00(26|27)', { [string][char][Convert]::ToInt32($args[0].Groups[1].Value, 16) })
}
$out = Join-Path $dir 'spells.json'
[IO.File]::WriteAllText($out, "[`n" + ($lines -join ",`n") + "`n]`n", (New-Object Text.UTF8Encoding $false))
Write-Host "$($spells.Count) spells written to $out"
