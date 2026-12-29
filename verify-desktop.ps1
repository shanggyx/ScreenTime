param([switch]$Online,[switch]$CustomStorage,[string]$Version="0.1.13",[string]$From="0.1.12",[string]$DataRoot=[IO.Path]::Combine('F:\','UserData','ScreenTime'))
$ErrorActionPreference='Stop'
$env:TEMP=$env:TMP=Join-Path $DataRoot 'Temp'
if($CustomStorage -and !$Online){throw 'Custom location validation uses the signed online manifest'}
$kindName=if($CustomStorage){'Custom'}else{'Desktop'}
$base=Join-Path $DataRoot "QA\$Version-$kindName-$(Get-Date -Format 'HHmmss')"
$build=Join-Path $DataRoot 'Builds'
New-Item -Path $base -ItemType Directory | Out-Null
Write-Output $base
function Invoke-QuietValidation([string]$file,[string]$arguments){
    $psi=[Diagnostics.ProcessStartInfo]::new($file,$arguments)
    $psi.WorkingDirectory=Split-Path $file
    $psi.CreateNoWindow=$true
    $psi.UseShellExecute=$false
    $psi.WindowStyle='Hidden'
    $psi.RedirectStandardOutput=$true
    $psi.RedirectStandardError=$true
    $process=[Diagnostics.Process]::Start($psi)
    if(!$process.WaitForExit(125000)){throw 'Verification timed out'}
    if($process.ExitCode){
        Write-Output $process.StandardOutput.ReadToEnd()
        Write-Output $process.StandardError.ReadToEnd()
        if($dir -and (Test-Path "$dir\StatsValidation\viewer-error.txt")){Get-Content "$dir\StatsValidation\viewer-error.txt"}
        if($dir){Get-ChildItem "$dir\Sandbox" -File -Filter '*.txt' | ForEach-Object {Write-Output $_.Name; Get-Content -LiteralPath $_.FullName}}
        throw "Validation failed for $file"
    }
}
$runner=Join-Path $base 'DesktopCheck.exe'
Invoke-QuietValidation "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" ('/nologo /codepage:65001 /platform:x64 /target:winexe /out:"'+$runner+'" "'+$PSScriptRoot+'\DesktopCheck.cs"')
$scenarios=if($Online){@('online')}else{@('legacy','buttons','history')}
foreach($kind in $scenarios){
    $dir=Join-Path $base $kind
    New-Item -ItemType Directory -Path $dir | Out-Null
    Copy-Item -LiteralPath "$build\$From\ScreenTime-Setup-$From.exe" -Destination "$dir\setup.exe"
    Invoke-QuietValidation "$dir\setup.exe" '--qa'
    # Keep the real released payload for the buttons/online upgrade. Older
    # releases cannot send the return page, so test that contract separately.
    # Use a private fixture only for a feature missing from the source release.
    # From 0.1.12 onwards the real source also supports custom storage.
    $needsFixture=($CustomStorage -and [version]$From -lt [version]'0.1.12') -or ($kind -in 'buttons','online' -and [version]$From -lt [version]'0.1.5') -or
                  ($kind -eq 'history' -and [version]$From -lt [version]'0.1.11')
    if($needsFixture){
        $fixture=Join-Path $dir 'fixture'
        & "$PSScriptRoot\build.ps1" -Version "$From.1" -DataRoot $DataRoot -StageDir $fixture
        Copy-Item -LiteralPath "$fixture\app.st" -Destination "$dir\Installed\app.st" -Force
    }
    $flags=if($CustomStorage){' --custom-storage'}else{''}
    Invoke-QuietValidation "$dir\Installed\ScreenTime.exe" ("--qa --seed"+$flags)
    if(!$CustomStorage){New-Item -ItemType Directory -Path "$dir\Sandbox\Updates" | Out-Null}
    if(!$Online){Copy-Item -LiteralPath "$build\$Version\app.st" -Destination "$dir\Sandbox\Updates\latest.st"}
    # Reuse the exact stable launcher from the installed generation.
    if($kind -eq 'legacy' -and (Test-Path -LiteralPath "$build\0.1.2\ScreenTime.exe")){
        Copy-Item -LiteralPath "$build\0.1.2\ScreenTime.exe" -Destination "$dir\Installed\ScreenTime.exe" -Force
    }
    if([version]$From -ge [version]'0.1.5'){
        foreach($name in @('app.st','ScreenTime.exe','ScreenTime.Stats.exe')){
            if($kind -eq 'legacy' -and $name -eq 'ScreenTime.exe'){continue}
            $expected=if($needsFixture -and $name -eq 'app.st'){"$fixture\app.st"}else{"$build\$From\$name"}
            if((Get-FileHash "$dir\Installed\$name").Hash -ne (Get-FileHash $expected).Hash){throw "Source build mismatch for $name"}
        }
    }
    Invoke-QuietValidation $runner ('"'+$dir+'" '+$Version+' '+$kind)
    Get-Content "$dir\Sandbox\restart-events.txt","$dir\Sandbox\return-focus.txt","$dir\Sandbox\tray-reopen.txt"
    Get-Content "$dir\Sandbox\desktop-ok.txt","$dir\Sandbox\toolbar-live.txt"
    Get-Content "$dir\Sandbox\window-title.txt","$dir\StatsValidation\window-title.txt"
    Get-Content "$dir\Sandbox\window-controls.txt","$dir\StatsValidation\window-controls.txt"
    if($kind -eq 'buttons' -or $Online){
        Get-Content "$dir\Sandbox\window-hover.txt" -TotalCount 6
        Get-Content "$dir\StatsValidation\window-hover.txt" -TotalCount 6
    }
    if($Online){
        if((Get-FileHash "$dir\Installed\app.st").Hash -ne (Get-FileHash "$build\$Version\app.st").Hash){throw 'Remote bytes mismatch'}
        Invoke-QuietValidation "$dir\Installed\ScreenTime.exe" ("--qa --verify-release"+$flags)
        if($CustomStorage){
            if((Test-Path "$dir\Sandbox\Updates\latest.st") -or
                (Get-FileHash "$dir\Sandbox\UpdateStore\latest.st").Hash -ne (Get-FileHash "$build\$Version\app.st").Hash -or
                !(Test-Path "$dir\Sandbox\HistoryStore\2026-01-01.tsv") -or !(Test-Path "$dir\Sandbox\RecoveryStore\2026-01-01.tsv")){
                throw 'Custom location check failed after restart'
            }
            Write-Output 'Custom locations, remote package and all records verified after restart'
        }
        Get-Content "$dir\Sandbox\live-release.txt"
    }
}
