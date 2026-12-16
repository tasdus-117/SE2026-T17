param([Parameter(Mandatory=$true)][string]$Player,[Parameter(Mandatory=$true)][string]$ExpectedCommit,[int]$TimeoutSeconds=40)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'FourPlayerHarnessChecks.ps1')
$root=Split-Path -Parent $PSScriptRoot
$exe=[IO.Path]::GetFullPath((Join-Path $root $Player));$build=Split-Path -Parent $exe
$identity=Read-FourPlayerJson (Join-Path $build 'four-player-build.json')
if($identity.Commit -ne $ExpectedCommit -or (Get-FourPlayerContentHash $build) -ne $identity.ContentSHA256){throw 'Build identity mismatch'}
if(-not('SmallArena.Tools.FourPlayerProcessJob' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot 'FourPlayerProcessJob.cs')}
$run=[guid]::NewGuid().ToString('N');$dir=Join-Path $root ('TestResults/FourPlayerHarness/Startup/'+$run)
New-Item -ItemType Directory -Force $dir|Out-Null
$udp=New-Object Net.Sockets.UdpClient(0);$port=$udp.Client.LocalEndPoint.Port;$udp.Dispose()
$summary=[ordered]@{Run=$run;Source=$ExpectedCommit;Build=$identity;IntendedTopology='Windows listen Host plus independent client; localhost KCP';Joined=0;Port=$port;Workers=@();Result='Failed';Error='';Cleanup=$false;UDPReusable=$false}
$job=New-Object SmallArena.Tools.FourPlayerProcessJob(($TimeoutSeconds*2+30));$workers=@();$watch=[Diagnostics.Stopwatch]::StartNew()
try{
 foreach($id in 0..1){
  $argsLine='-batchmode -nographics -silent-crashes --arena-port '+$port+' --four-player-harness '+$id+' --four-results "'+$dir+'" --four-run '+$run+' --four-port '+$port+' --four-max-runtime '+($TimeoutSeconds*2+20)+' -logFile "'+(Join-Path $dir "player-$id.log")+'"'
  $worker=$job.Start($exe,$argsLine,$build,(Join-Path $dir "stdout-$id.log"),(Join-Path $dir "stderr-$id.log"));$workers+= $worker
  $summary.Workers+=@{PID=$worker.Id;Role=$id;Arguments=$argsLine}
  $step=[Diagnostics.Stopwatch]::StartNew();$joined=$false
  while($step.Elapsed.TotalSeconds -lt $TimeoutSeconds){
   if($worker.HasExited){throw "Worker$id exited $($worker.ExitCode)"}
   $file=Get-ChildItem -LiteralPath $dir -Filter "stream-$id-*.jsonl"|Sort-Object { [int]([IO.Path]::GetFileNameWithoutExtension($_.Name).Split('-')[-1]) }|Select-Object -Last 1
   if($file){$line=Get-Content -LiteralPath $file.FullName -Tail 1;try{$f=$line|ConvertFrom-Json}catch{$f=$null}
    if($f){if($f.fault){throw $f.fault};if($f.commit -ne $ExpectedCommit -or $f.reconnectProtocol -ne 11){throw 'Source/protocol mismatch'};if($f.connected -and $f.members.Count -eq $id+1){$joined=$true;$summary.Joined=$id+1;break}}
   };Start-Sleep -Milliseconds 100
  }
  if(-not $joined){$summary.LastFrame=$f;throw "Startup timeout worker$id; probe=$($f.entryProbe)"}
 }
 $summary.Result='Passed'
 foreach($id in 0..1){Write-FourPlayerJson (Join-Path $dir "command-$id-1.json") @{sequence=1;action='shutdown'}}
 foreach($worker in $workers){if(-not $worker.WaitForExit(10000) -or $worker.ExitCode -ne 0){throw 'Unclean player exit'}}
}catch{$summary.Result='Failed';$summary.Error=$_.Exception.Message}
finally{
 $job.Dispose();$summary.Cleanup=@($workers|Where-Object {-not $_.HasExited}).Count -eq 0
 $probe=New-Object Net.Sockets.UdpClient([Net.Sockets.AddressFamily]::InterNetwork)
 try{$probe.Client.ExclusiveAddressUse=$true;$probe.Client.Bind((New-Object Net.IPEndPoint([Net.IPAddress]::Any,$port)));$summary.UDPReusable=$true}
 catch{$summary.Result='Failed';$summary.Error+='; UDP port still in use'}finally{$probe.Dispose()}
 $summary.Duration=$watch.Elapsed.TotalSeconds
 $summary|ConvertTo-Json -Depth 12|Set-Content (Join-Path $dir 'summary.json') -Encoding UTF8
 Write-Output "Evidence=$dir; result=$($summary.Result); joined=$($summary.Joined); $($summary.Error)"
 foreach($worker in $workers){$worker.Dispose()}
}
if($summary.Result -ne 'Passed'){exit 1}
