Set-CimInstance -Query "SELECT * FROM Win32_PageFileSetting WHERE Name='D:\pagefile.sys'" -Property @{InitialSize=40960;MaximumSize=49152}
Get-CimInstance Win32_PageFileSetting | Format-List Name,InitialSize,MaximumSize
