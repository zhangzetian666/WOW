param([Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'profiles\leveling'
if (!(Test-Path -LiteralPath (Join-Path $Destination 'WoWProbe.exe')) -and
    !(Get-ChildItem -LiteralPath $Destination -Filter 'WoWProbe-*.exe' -File)) {
    throw 'Choose the directory containing the leveling client.'
}
# Never mix a new map with an existing local plan or draft.
foreach ($name in @('quick-patrol.json','quick-patrol-recording.json','quick-corpse-route.json','quick-npc-progress.json','patrol-routes')) {
    if (Test-Path -LiteralPath (Join-Path $Destination $name)) {
        Write-Output 'Keeping existing local settings.'
        return
    }
}
foreach ($name in @('patrol-routes','quick-corpse-route.json','quick-patrol.json')) {
    Copy-Item -LiteralPath (Join-Path $source $name) -Destination $Destination -Recurse
}
Write-Output 'Leveling settings installed.'
