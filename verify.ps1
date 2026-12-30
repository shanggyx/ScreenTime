param([switch]$RequireIconPair,[string]$Version="0.1.14",[string]$From="0.1.13",[string]$DataRoot=[IO.Path]::Combine('F:\','UserData','ScreenTime'))
$ErrorActionPreference='Stop'
$env:TMP=$env:TEMP=Join-Path $DataRoot 'Temp'
$build=Join-Path $DataRoot Builds
$q=Join-Path $DataRoot "QA\$Version"
if(Test-Path $q){$q+='-'+(Get-Date -Format HHmmss)}
New-Item -ItemType Directory -Path $q | Out-Null
Write-Output $q
function Invoke-QuietTest([string]$exe,[string]$parameters){
$start=New-Object Diagnostics.ProcessStartInfo
$start.FileName=$exe;$start.Arguments=$parameters;$start.WorkingDirectory=Split-Path $exe
$start.CreateNoWindow=$true;$start.UseShellExecute=$false;$start.WindowStyle='Hidden'
$p=[Diagnostics.Process]::Start($start)
if(!$p.WaitForExit(60000)){throw "Timed out"}
if($p.ExitCode){if(Test-Path "$q\StatsValidation\viewer-error.txt"){Get-Content "$q\StatsValidation\viewer-error.txt"};if(Test-Path "$q\Sandbox\error.txt"){Get-Content "$q\Sandbox\error.txt"};throw "Failed $exe $parameters"}
}
Copy-Item "$build\$From\ScreenTime-Setup-$From.exe" "$q\setup.exe"
Invoke-QuietTest "$q\setup.exe" '--qa'
$exe="$q\Installed\ScreenTime.exe"
$test="$q\Sandbox"
Invoke-QuietTest $exe '--qa --seed'
New-Item -ItemType Directory -Path "$test\Updates" | Out-Null
$feed="$test\Updates\latest.st"
$patch=[IO.File]::ReadAllBytes("$build\$Version\app.st")
$patch[400]=$patch[400] -bxor 1
[IO.File]::WriteAllBytes($feed,$patch)
Invoke-QuietTest $exe '--qa --tamper'
Copy-Item "$build\$Version\app.st" -Destination $feed -Force
Invoke-QuietTest $exe '--qa --upgrade'
for($i=0;$i -lt 60 -and !(Test-Path "$test\upgrade-ok.txt");$i++){Start-Sleep -Milliseconds 150}
if(!(Test-Path "$test\upgrade-ok.txt") -or (Get-Content "$test\upgrade-ok.txt") -ne $Version){
    if(Test-Path "$test\error.txt"){Get-Content "$test\error.txt"}
    throw "Restart failed"
}
Write-Output "Update, restart, config, data OK"
Copy-Item -LiteralPath "$build\$Version\latest.json" -Destination "$test\Updates\latest.json"
Invoke-QuietTest $exe '--qa --verify-manifest'
Get-Content "$test\manifest-ok.txt"
Invoke-QuietTest $exe '--qa'
if((Get-Content "$test\tests-ok.txt") -ne $Version){throw "Stats failure"}
Write-Output "Statistics and snapshots OK"
$iconArgs=if($RequireIconPair){'--qa --icon-tests --require-icon-pair'}else{'--qa --icon-tests'}
Invoke-QuietTest $exe $iconArgs
Get-Content "$test\icons-ok.txt"
Invoke-QuietTest $exe '--qa --reopen-icons'
Get-Content "$test\icons-reopen.txt"
$patchCheck=Join-Path $test 'PatchCheck'
New-Item -ItemType Directory -Path $patchCheck | Out-Null
Copy-Item "$build\$From\ScreenTime-Setup-$From.exe" "$patchCheck\setup.exe"
Invoke-QuietTest "$patchCheck\setup.exe" '--qa'
[IO.File]::WriteAllText("$patchCheck\from.txt",$From)
$links=Join-Path $test 'TestLinks'
New-Item -ItemType Directory -Path "$links\Physical" | Out-Null
New-Item -ItemType Junction -Path "$links\Alias" -Target "$links\Physical" | Out-Null
Invoke-QuietTest $exe '--qa --storage-tests'
Get-Content "$test\storage-timing.txt"
Get-Content "$test\storage-ok.txt"
Get-Content "$test\interaction-ok.txt"
Invoke-QuietTest $exe '--qa --storage-interrupt'
Invoke-QuietTest $exe '--qa --storage-reopen'
Get-Content "$test\storage-reopen.txt"
Invoke-QuietTest "$patchCheck\Installed\ScreenTime.exe" '--qa --seed'
if((Get-Content "$patchCheck\Sandbox\seed.txt") -ne $Version){throw 'Custom cache restart failed'}
Write-Output "Verified signed custom-cache patch on prior launcher"
$full="$q\Full"
New-Item -ItemType Directory -Path $full | Out-Null
Copy-Item "$build\$Version\ScreenTime-Setup-$Version.exe" "$full\setup.exe"
Invoke-QuietTest "$full\setup.exe" '--qa'
$q=$full
Invoke-QuietTest "$full\Installed\ScreenTime.exe" '--qa --smoke'
Get-Content "$full\Sandbox\runtime-ok.txt"
Invoke-QuietTest "$full\Installed\ScreenTime.exe" '--qa --cut'
Invoke-QuietTest "$full\Installed\ScreenTime.exe" '--qa --recover'
Get-Content "$full\Sandbox\recovered.txt"
Invoke-QuietTest "$full\Installed\ScreenTime.Stats.exe" '--qa'
if((Get-Content "$full\StatsValidation\viewer-ok.txt") -ne $Version){throw 'Viewer failed'}
Get-Content "$full\StatsValidation\reader-check.txt"
Get-Content "$test\period-tests.txt"
Get-Content "$test\settings-tests.txt"
Get-Content "$test\boots.txt"
