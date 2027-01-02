param([switch]$Package)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $root=Split-Path $PSScriptRoot
    if(Test-Path "$root\obj\cargo\bin\cargo.exe"){
        $env:RUSTUP_HOME="$root\obj\rustup"
        $env:CARGO_HOME="$root\obj\cargo"
        $env:PATH="$env:CARGO_HOME\bin;$root\obj\w64devkit\bin;$env:PATH"
        $env:RUSTFLAGS='-C link-self-contained=yes'
    }
    & "$PSScriptRoot\pawn.ps1"
    cargo test --locked --release
    if($LASTEXITCODE){throw 'Rust tests failed'}
    cargo build --locked --release
    if($LASTEXITCODE){throw 'Rust build failed'}
    if($Package){
        $out=Join-Path $PSScriptRoot 'target\native-package'
        New-Item -ItemType Directory -Force $out | Out-Null
        Copy-Item 'target\release\fossil-dock.exe',"$root\LICENSE",'README.md' $out -Force
        New-Item -ItemType Directory -Force "$out\hardware" | Out-Null
        Copy-Item target/release/dock-sensors.exe "$out\hardware\DockSensors.exe" -Force
        Copy-Item target/pawn/THIRD-PARTY-NOTICES.txt "$out\hardware" -Force
        Copy-Item src/bin/dock-sensors.rs,pawn.ps1 "$out\hardware" -Force
        $target = (rustc -vV | Select-String "^host: ").Line.Split(" ")[1]
        $meta = cargo metadata --format-version 1 --offline --locked --filter-platform $target | ConvertFrom-Json
        if($LASTEXITCODE){throw "Dependency metadata failed"}
        $notices = foreach($pkg in $meta.packages){
            if(!$pkg.source){continue}
            "$($pkg.name) $($pkg.version) - $($pkg.license)"
            Get-ChildItem (Split-Path $pkg.manifest_path) -Filter "LICENSE*" |
                Where-Object Name -NotMatch "apache" | ForEach-Object {Get-Content $_.FullName -Raw -Encoding UTF8}
        }
        $notices | Set-Content "$out\THIRD-PARTY.txt" -Encoding utf8
        Copy-Item "Start-Rust.cmd" $out -Force
        Compress-Archive -Path "$out\*" -DestinationPath "$root\Fossil-Rust-win64.zip" -Force
    }
} finally {Pop-Location}
