$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$buildDir = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $buildDir | Out-Null
& $compiler /nologo /target:winexe /optimize+ /codepage:65001 /out:dist\CS2Ready.exe /reference:System.Management.dll Ready.cs
if ($LASTEXITCODE) { throw 'C# compilation failed' }

$installer = New-Object -ComObject WindowsInstaller.Installer
$msi = Join-Path $buildDir 'CS2-Ready-1.0.0.msi'
if (Test-Path $msi) { Remove-Item -LiteralPath $msi }
$db = $installer.OpenDatabase($msi, 3)
function Sql([string]$query) {
    $view = $db.OpenView($query)
    try { $view.Execute() } finally { $view.Close() }
}
function Row([string]$table, [string[]]$values) {
    $record = $installer.CreateRecord($values.Count)
    for ($i = 0; $i -lt $values.Count; $i++) {
        if ($values[$i] -ne '') { $record.StringData($i+1) = $values[$i] }
    }
    $view = $db.OpenView("SELECT * FROM $table")
    $view.Execute()
    try { $view.Modify(1, $record) } finally { $view.Close() }
}
$summary = $db.SummaryInformation(20)
$summary.Property(2) = 'Installation Database'
$summary.Property(3) = 'CS2 Ready'
$summary.Property(4) = 'CS2 Ready'
$summary.Property(7) = 'Intel;1033'
$summary.Property(9) = [guid]::NewGuid().ToString('B').ToUpper()
$summary.Property(14) = [int]200
$summary.Property(15) = [int]2
$summary.Persist()

Sql 'CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` CHAR(0) NOT NULL LOCALIZABLE PRIMARY KEY `Property`)'
Row Property ProductName,'CS2 Ready'
Row Property ProductVersion,'1.0.0'
Row Property Manufacturer,'CS2 Ready'
Row Property ProductLanguage,'1033'
Row Property ProductCode,'{59DA8106-1D39-4EF9-9D31-97792F68A620}'
Row Property UpgradeCode,'{B063C2BF-4FCB-40D2-A766-C54E5D91D9DA}'
Row Property ARPNOMODIFY,'1'
Sql 'CREATE TABLE `Directory` (`Directory` CHAR(72) NOT NULL, `Directory_Parent` CHAR(72), `DefaultDir` CHAR(255) NOT NULL LOCALIZABLE PRIMARY KEY `Directory`)'
Row Directory TARGETDIR,'','SourceDir'
Row Directory LocalAppDataFolder,TARGETDIR,'.'
Row Directory DesktopFolder,TARGETDIR,'.'
Row Directory ProgramMenuFolder,TARGETDIR,'.'
Row Directory AppsDir,LocalAppDataFolder,Programs
Row Directory INSTALLDIR,AppsDir,'CS2Ready'
Sql 'CREATE TABLE `Component` (`Component` CHAR(72) NOT NULL, `ComponentId` CHAR(38), `Directory_` CHAR(72) NOT NULL, `Attributes` SHORT NOT NULL, `Condition` CHAR(255), `KeyPath` CHAR(72) PRIMARY KEY `Component`)'
Row Component Ready,'{F05D6EF3-94E0-4A8B-9941-A72EE20479DF}',INSTALLDIR,4,'',Installed
Sql 'CREATE TABLE `Registry` (`Registry` CHAR(72) NOT NULL, `Root` SHORT NOT NULL, `Key` CHAR(255) NOT NULL LOCALIZABLE, `Name` CHAR(255) LOCALIZABLE, `Value` CHAR(0) LOCALIZABLE, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Registry`)'
Row Registry Installed,1,'Software\CS2Ready','Version','1.0.0',Ready
Sql 'CREATE TABLE `Feature` (`Feature` CHAR(38) NOT NULL, `Feature_Parent` CHAR(38), `Title` CHAR(64) LOCALIZABLE, `Description` CHAR(255) LOCALIZABLE, `Display` SHORT, `Level` SHORT NOT NULL, `Directory_` CHAR(72), `Attributes` SHORT NOT NULL PRIMARY KEY `Feature`)'
Row Feature Main,'','CS2 Ready','',1,1,INSTALLDIR,0
Sql 'CREATE TABLE `FeatureComponents` (`Feature_` CHAR(38) NOT NULL, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Feature_`, `Component_`)'
Row FeatureComponents Main,Ready
Sql 'CREATE TABLE `File` (`File` CHAR(72) NOT NULL, `Component_` CHAR(72) NOT NULL, `FileName` CHAR(255) NOT NULL LOCALIZABLE, `FileSize` LONG NOT NULL, `Version` CHAR(72), `Language` CHAR(20), `Attributes` SHORT, `Sequence` SHORT NOT NULL PRIMARY KEY `File`)'
$exe = Get-Item dist\CS2Ready.exe
Row File ReadyExe,Ready,'READY.EXE|CS2Ready.exe',$exe.Length,'1.0.0.0','',512,1
Sql 'CREATE TABLE `Media` (`DiskId` SHORT NOT NULL, `LastSequence` SHORT NOT NULL, `DiskPrompt` CHAR(64) LOCALIZABLE, `Cabinet` CHAR(255), `VolumeLabel` CHAR(32), `Source` CHAR(72) PRIMARY KEY `DiskId`)'
Row Media 1,1,'','#ready.cab','',''
Sql 'CREATE TABLE `Shortcut` (`Shortcut` CHAR(72) NOT NULL, `Directory_` CHAR(72) NOT NULL, `Name` CHAR(128) NOT NULL LOCALIZABLE, `Component_` CHAR(72) NOT NULL, `Target` CHAR(72) NOT NULL, `Arguments` CHAR(255), `Description` CHAR(255) LOCALIZABLE, `Hotkey` SHORT, `Icon_` CHAR(72), `IconIndex` SHORT, `ShowCmd` SHORT, `WkDir` CHAR(72) PRIMARY KEY `Shortcut`)'
foreach ($dir in 'DesktopFolder','ProgramMenuFolder') {
    Row Shortcut "Ready$dir",$dir,'CS2READY|CS2 Ready',Ready,'[#ReadyExe]','','CS2 Ready','','','',1,INSTALLDIR
}
Sql 'CREATE TABLE `InstallExecuteSequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)'
$actions = [ordered]@{
    CostInitialize=800; FileCost=900; CostFinalize=1000; InstallValidate=1400
    InstallInitialize=1500; ProcessComponents=1600; UnpublishFeatures=1800
    RemoveRegistryValues=2600; RemoveShortcuts=3200; RemoveFiles=3500
    RemoveFolders=3600; InstallFiles=4000; CreateShortcuts=4500
    WriteRegistryValues=5000; RegisterUser=6000; RegisterProduct=6100
    PublishFeatures=6300; PublishProduct=6400; InstallFinalize=6600
}
foreach ($key in $actions.Keys) { Row InstallExecuteSequence $key,'',$actions[$key] }

Push-Location $buildDir
try {
    Copy-Item CS2Ready.exe ReadyExe -Force
    & "$env:WINDIR\System32\makecab.exe" ReadyExe ready.cab
    if ($LASTEXITCODE) { throw 'Cabinet creation failed' }
    $stream = $installer.CreateRecord(2)
    $stream.StringData(1) = 'ready.cab'
    $stream.SetStream(2, (Resolve-Path ready.cab).Path)
    $view = $db.OpenView('SELECT * FROM `_Streams`')
    $view.Execute()
    $view.Modify(1, $stream)
    $view.Close()
    $db.Commit()
    Remove-Item ReadyExe,ready.cab
} finally { Pop-Location }
$summary = $view = $db = $installer = $stream = $null
[GC]::Collect()
[GC]::WaitForPendingFinalizers()
Get-FileHash $exe.FullName,$msi | Format-List Path,Hash