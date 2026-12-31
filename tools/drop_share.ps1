$log = 'C:\SiaGlobe\Arhive\SiaSync\Projects\RELEASE\SiaScreens\drop_share.log'
Remove-Item $log -Force -ErrorAction SilentlyContinue
function P($m){ $t=(Get-Date -Format 'HH:mm:ss'); ("$t  " + $m) | Tee-Object -FilePath $log -Append }

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(544)
P ("START  admin=" + $admin)

P "-- shares BEFORE --"
Get-SmbShare | ForEach-Object { P ("   " + $_.Name + "   " + $_.Path) }

P "-- step 1: Remove-SmbShare -Name Screenshots -Force --"
try { Remove-SmbShare -Name 'Screenshots' -Force -ErrorAction Stop; P "   Remove-SmbShare: OK" }
catch { P ("   Remove-SmbShare ERR: " + $_.Exception.Message) }

P "-- shares after step 1 --"
Get-SmbShare | ForEach-Object { P ("   " + $_.Name) }

P "-- step 2: net share Screenshots /delete --"
$r = & net share 'Screenshots' /delete 2>&1
P ("   net output: " + (($r | Out-String).Trim()))
P ("   net exit = " + $LASTEXITCODE)

P "-- shares FINAL --"
Get-SmbShare | ForEach-Object { P ("   " + $_.Name) }

P "-- who holds it --"
try { Get-SmbSession -ErrorAction Stop | ForEach-Object { P ("   session " + $_.ClientComputerName + " opens=" + $_.NumOpens) } } catch { P "   no sessions" }
try { Get-SmbOpenFile -ErrorAction Stop | ForEach-Object { P ("   open " + $_.Path) } } catch { P "   no open files" }

P "-- UNC check --"
P ("   Test-Path \\" + $env:COMPUTERNAME + "\Screenshots = " + (Test-Path ("\\" + $env:COMPUTERNAME + "\Screenshots")))
P "DONE"
