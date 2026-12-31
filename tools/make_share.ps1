$log = 'C:\SiaGlobe\Arhive\SiaSync\Projects\RELEASE\SiaScreens\make_share.log'
Remove-Item $log -Force -ErrorAction SilentlyContinue
function P($m){ $t=(Get-Date -Format 'HH:mm:ss'); ("$t  " + $m) | Tee-Object -FilePath $log -Append }

$dir = 'C:\SiaGlobe\Arhive\SiaSync\Projects\RELEASE\SiaScreens\Screenshots'
$name = 'Screenshots'

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(544)
P ("START  admin=" + $admin)
P ("dir exists = " + (Test-Path $dir))

P "-- step 1: New-SmbShare (read only) --"
try {
  $everyone = (New-Object System.Security.Principal.SecurityIdentifier('S-1-1-0')).Translate([System.Security.Principal.NTAccount]).Value
  P ("   everyone = " + $everyone)
  Remove-SmbShare -Name $name -Force -ErrorAction SilentlyContinue
  New-SmbShare -Name $name -Path $dir -ReadAccess $everyone -ErrorAction Stop | Out-Null
  P "   New-SmbShare: OK"
} catch { P ("   New-SmbShare ERR: " + $_.Exception.Message) }

P "-- step 2: firewall (File and Printer Sharing by resource id) --"
try { Set-NetFirewallRule -Group '@FirewallAPI.dll,-28502' -Enabled True -Profile Any -ErrorAction Stop; P "   firewall: OK" }
catch { P ("   firewall ERR: " + $_.Exception.Message) }

P "-- shares FINAL --"
Get-SmbShare | ForEach-Object { P ("   " + $_.Name + "   " + $_.Path) }

P "-- access --"
try { Get-SmbShareAccess -Name $name -ErrorAction Stop | ForEach-Object { P ("   " + $_.AccountName + " = " + $_.AccessRight) } } catch { P "   нет доступа к списку" }

$unc = "\\" + $env:COMPUTERNAME + "\" + $name
P ("-- UNC: " + $unc + " = " + (Test-Path $unc))
P "DONE"
