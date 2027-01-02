# Keep the two driver-verified modules replaceable at build time.
$source='https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/v0.9.6'
$assets=@{
    'AMDFamily17.bin'='099DC01D6DB97EA997FEC4A461E191CC64B9D7CE47C9D2153C451C56C2ADCF50'
    'LpcIO.bin'='3DCF8B2BC80FF642D97C4608511A818642B5BF315FF53DF3DF393D043E71D101'
    'THIRD-PARTY-NOTICES.txt'='A60D5EE62F4D700CAFF38566F42874D554B8B530437C72804FB28B958CFBDA9B'
}
New-Item -ItemType Directory -Force target/pawn | Out-Null
foreach($name in $assets.Keys){
    $file="target/pawn/$name"
    $remote=if($name.EndsWith('.bin')){"LibreHardwareMonitorLib/Resources/PawnIo/$name"}else{$name}
    if(!(Test-Path $file)){Invoke-WebRequest -UseBasicParsing "$source/$remote" -OutFile $file}
    if((Get-FileHash $file).Hash -ne $assets[$name]){throw "Invalid checksum: $name"}
}
