param([string]$Version="0.1.13",[string]$DataRoot=[IO.Path]::Combine('F:\','UserData','ScreenTime'),[string]$StageDir="")
$ErrorActionPreference='Stop'
$src=$PSScriptRoot
$out=if($StageDir){$StageDir}else{Join-Path $DataRoot "Builds\$Version"}
$env:TMP=$env:TEMP=Join-Path $DataRoot 'Temp'
New-Item -ItemType Directory -Force -Path $out,$env:TMP | Out-Null
$fw="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
function Invoke-BackgroundBuild([string]$exe,[string]$argLine) {
    $psi=New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName=$exe
    $psi.Arguments=$argLine
    $psi.WorkingDirectory=$out
    $psi.UseShellExecute=$false
    $psi.CreateNoWindow=$true
    $psi.WindowStyle='Hidden'
    $psi.RedirectStandardOutput=$true
    $psi.RedirectStandardError=$true
    $p=[System.Diagnostics.Process]::Start($psi)
    $stdout=$p.StandardOutput.ReadToEnd()
    $stderr=$p.StandardError.ReadToEnd()
    $p.WaitForExit()
    if($stdout){Write-Output $stdout}
    if($p.ExitCode){throw "$exe failed $stderr"}
}
function Build-Assembly([string]$line){
    Invoke-BackgroundBuild "$fw\csc.exe" "/nologo /optimize+ /platform:x64 /utf8output /codepage:65001 /r:System.Security.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll $line"
}
Add-Type -AssemblyName System.Drawing
$img=New-Object System.Drawing.Bitmap(64,64)
$g=[Drawing.Graphics]::FromImage($img)
$g.SmoothingMode='AntiAlias'
$brush=New-Object Drawing.SolidBrush([Drawing.Color]::FromArgb(232,90,39))
$g.FillEllipse($brush,1,1,62,62)
$pen=New-Object Drawing.Pen([Drawing.Color]::White,4)
$pen.StartCap=$pen.EndCap='Round'
$g.DrawEllipse($pen,11,11,42,42)
$g.DrawLine($pen,32,19,32,32)
$g.DrawLine($pen,32,32,41,37)
$mem=New-Object IO.MemoryStream
$img.Save($mem,[Drawing.Imaging.ImageFormat]::Png)
$bw=New-Object IO.BinaryWriter([IO.File]::Create("$out\app.ico"))
$bw.Write([byte[]](0,0,1,0,1,0,64,64,0,0,1,0,32,0));$bw.Write([int]$mem.Length);$bw.Write([int]22);$bw.Write($mem.ToArray());$bw.Dispose()
$g.Dispose();$img.Dispose()
$assemblyVersion=if(([version]$Version).Revision -lt 0){$Version+'.0'}else{$Version}
$gen='[assembly:System.Reflection.AssemblyVersion("'+$assemblyVersion+'")][assembly:System.Reflection.AssemblyProduct("ScreenTime")]'
[IO.File]::WriteAllText("$out\version.cs",$gen)
$hostFile='"'+$src+'\Host.cs" "'+$src+'\StorageDefaults.cs"'
Build-Assembly "/t:exe /out:Signer.exe /define:BUILD $hostFile `"$src\RemoteUpdate.cs`""
$keydir=Join-Path $DataRoot 'Publisher'
New-Item -ItemType Directory -Force -Path $keydir | Out-Null
if(Test-Path "$keydir\signing.dat"){Copy-Item "$keydir\signing.dat" "$out\signing.dat" -Force}
$libs="/lib:$fw\WPF /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:System.Xaml.dll"
$files=(@('Tracking','ApplicationIcons','IconResolver','IconTests','StorageDefaults','Storage','Migration','TransferRecovery','StorageUI','MigrationDialog','StorageTests','InteractionTests','Desk','WindowFrame','Toolbar','History','ToolbarTests','Views','Periods','selections','Preview','PeriodTests','Settings','Return','UpdateTests','RemoteUpdate','ReleaseUI') | ForEach-Object {'"'+$src+'\'+$_+'.cs"'}) -join ' '
Build-Assembly "/t:library /out:ScreenTime.UI.dll /resource:`"$src\releases.json`",releases $libs $files version.cs"
$releaseArg=if($StageDir){""}else{' "'+$src+'\releases.json"'}
Invoke-BackgroundBuild "$out\Signer.exe" "$Version ScreenTime.UI.dll app.st$releaseArg"
Move-Item -LiteralPath "$out\signing.dat" -Destination "$keydir\signing.dat" -Force
Build-Assembly "/t:winexe /win32icon:app.ico /resource:public.txt,public /out:ScreenTime.exe $hostFile version.cs"
Build-Assembly "/t:winexe /win32icon:app.ico /define:BROWSE /resource:public.txt,public /out:ScreenTime.Stats.exe $hostFile version.cs"
Build-Assembly "/t:winexe /win32icon:app.ico /define:INSTALL /resource:ScreenTime.Stats.exe,stats /resource:public.txt,public /resource:ScreenTime.exe,host /resource:app.st,app /out:ScreenTime-Setup-$Version.exe $hostFile version.cs"
Get-FileHash "$out\app.st","$out\ScreenTime-Setup-$Version.exe" | Format-Table Path,Hash -AutoSize
