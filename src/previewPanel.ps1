$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
Push-Location $PSScriptRoot
try {
 & "$fx\csc.exe" /nologo /codepage:65001 /target:winexe /out:..\PanelTest.exe /lib:"$fx\WPF" /link:..\TrayInterop.dll /r:Microsoft.VisualBasic.dll,PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll ..\archive\PanelTest.cs AppBar.cs Launcher.cs LauncherTouchpad.cs WinKey.cs Status.cs Sensors.cs Indicators.cs Center.cs Tray.cs HighDpi.cs WindowMarks.cs AppWindows.cs Header.cs
 if($LASTEXITCODE){throw "Build failed"}
} finally {Pop-Location}












