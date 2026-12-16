param([Parameter(Mandatory)][string]$Package,[Parameter(Mandatory)][string[]]$Expected)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$taskZip=[IO.Compression.ZipFile]::OpenRead($Package)
try{
    if($taskZip.Entries.Count -ne $Expected.Count -or @($taskZip.Entries.FullName | Select-Object -Unique).Count -ne $Expected.Count){throw 'Duplicate or missing ZIP entries'}
    foreach($taskEntry in $taskZip.Entries){if($taskEntry.FullName -cnotin $Expected){throw ('Unexpected entry '+$taskEntry.FullName)}}
    $taskReader=New-Object IO.StreamReader($taskZip.GetEntry('SHA256SUMS.txt').Open())
    try{$taskManifest=$taskReader.ReadToEnd()}finally{$taskReader.Dispose()}
    $taskHashes=@{}
    foreach($taskLine in ($taskManifest -split "\r?\n" | Where-Object {$_})){if($taskLine -notmatch '^([0-9A-Fa-f]{64})  (.+)$'){throw 'Invalid hash manifest'};$taskName=$Matches[2];if($taskHashes.ContainsKey($taskName) -or $taskName -ceq 'SHA256SUMS.txt' -or $taskName -cnotin $Expected){throw 'Invalid manifest entry'};$taskHashes[$taskName]=$Matches[1]}
    if($taskHashes.Count -ne $Expected.Count-1){throw 'Incomplete hash manifest'}
    foreach($taskEntry in $taskZip.Entries){
        if($taskEntry.FullName -ceq 'SHA256SUMS.txt'){continue}
        $taskStream=$taskEntry.Open();$taskSha=[Security.Cryptography.SHA256]::Create()
        try{$taskHash=[BitConverter]::ToString($taskSha.ComputeHash($taskStream)).Replace('-','')}finally{$taskSha.Dispose();$taskStream.Dispose()}
        if($taskHash -ne $taskHashes[$taskEntry.FullName]){throw ('Hash mismatch '+$taskEntry.FullName)}
    }
    'PASS paired package whitelist, no duplicate DLLs/entries, complete SHA256 manifest and all entry hashes'
}finally{$taskZip.Dispose()}
