param([switch]$Online,[string]$Version="0.1.5",[string]$From="0.1.4",[string]$DataRoot="F:\UserData\ScreenTime")
$ErrorActionPreference='Stop'
$env:TEMP=$env:TMP=Join-Path $DataRoot 'Temp'
$base=Join-Path $DataRoot "QA\$Version-Desktop-$(Get-Date -Format 'HHmmss')"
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
        if($dir){Get-ChildItem "$dir\Sandbox" -File -Filter '*.txt' | ForEach-Object {Write-Output $_.Name; Get-Content -LiteralPath $_.FullName}}
        throw "Validation failed for $file"
    }
}
$runner=Join-Path $base 'DesktopCheck.exe'
Invoke-QuietValidation "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" ('/nologo /platform:x64 /target:winexe /out:"'+$runner+'" "'+$PSScriptRoot+'\DesktopCheck.cs"')
$scenarios=if($Online){@('online')}else{@('legacy','buttons')}
foreach($kind in $scenarios){
    $dir=Join-Path $base $kind
    New-Item -ItemType Directory -Path $dir | Out-Null
    Copy-Item -LiteralPath "$build\$From\ScreenTime-Setup-$From.exe" -Destination "$dir\setup.exe"
    Invoke-QuietValidation "$dir\setup.exe" '--qa'
    if($kind -in 'buttons','online'){
        $fixture=Join-Path $dir 'fixture'
        & "$PSScriptRoot\build.ps1" -Version "$From.99" -DataRoot $DataRoot -StageDir $fixture
        Copy-Item -LiteralPath "$fixture\app.st" -Destination "$dir\Installed\app.st" -Force
    }
    Invoke-QuietValidation "$dir\Installed\ScreenTime.exe" '--qa --seed'
    New-Item -ItemType Directory -Path "$dir\Sandbox\Updates" | Out-Null
    if(!$Online){Copy-Item -LiteralPath "$build\$Version\app.st" -Destination "$dir\Sandbox\Updates\latest.st"}
    # Reuse the exact stable launcher from the installed generation.
    if(Test-Path -LiteralPath "$build\0.1.2\ScreenTime.exe"){
        Copy-Item -LiteralPath "$build\0.1.2\ScreenTime.exe" -Destination "$dir\Installed\ScreenTime.exe" -Force
    }
    Invoke-QuietValidation $runner ('"'+$dir+'" '+$Version+' '+$kind)
    Get-Content "$dir\Sandbox\restart-events.txt"
    Get-Content "$dir\Sandbox\desktop-ok.txt"
    if($Online){
        if((Get-FileHash "$dir\Installed\app.st").Hash -ne (Get-FileHash "$build\$Version\app.st").Hash){throw 'Remote bytes mismatch'}
        Invoke-QuietValidation "$dir\Installed\ScreenTime.exe" '--qa --verify-release'
        Get-Content "$dir\Sandbox\live-release.txt"
    }
}
