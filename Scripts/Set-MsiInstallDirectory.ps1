[CmdletBinding()]
param([Parameter(Mandatory)] [string] $MsiPath)

$ErrorActionPreference = 'Stop'
$path = (Resolve-Path -LiteralPath $MsiPath).Path
$installer = New-Object -ComObject WindowsInstaller.Installer
$database = $installer.GetType().InvokeMember('OpenDatabase', 'InvokeMethod', $null, $installer, @($path, 1))

function Invoke-MsiQuery([string] $Query, $Parameters = $null, [switch] $ReadValue) {
    $view = $database.GetType().InvokeMember('OpenView', 'InvokeMethod', $null, $database, @($Query))
    try {
        $null = $view.GetType().InvokeMember('Execute', 'InvokeMethod', $null, $view, @($Parameters))
        if ($ReadValue) {
            $record = $view.GetType().InvokeMember('Fetch', 'InvokeMethod', $null, $view, $null)
            if ($record) {
                try { $record.GetType().InvokeMember('StringData', 'GetProperty', $null, $record, @(1)) }
                finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($record) }
            }
        }
    }
    finally {
        $null = $view.GetType().InvokeMember('Close', 'InvokeMethod', $null, $view, $null)
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
    }
}

try {
    $current = Invoke-MsiQuery 'SELECT `Value` FROM `Property` WHERE `Property` = ''SecureCustomProperties''' -ReadValue
    if (($current -split ';') -notcontains 'TARGETDIR') {
        $value = (@($current, 'TARGETDIR') | Where-Object { $_ }) -join ';'
        $parameters = $installer.GetType().InvokeMember('CreateRecord', 'InvokeMethod', $null, $installer, @(1))
        try {
            $parameters.GetType().InvokeMember('StringData', 'SetProperty', $null, $parameters, @(1, $value))
            if ($null -ne $current) {
                Invoke-MsiQuery 'UPDATE `Property` SET `Value` = ? WHERE `Property` = ''SecureCustomProperties''' $parameters
            }
            else {
                Invoke-MsiQuery 'INSERT INTO `Property` (`Property`, `Value`) VALUES (''SecureCustomProperties'', ?)' $parameters
            }
        }
        finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($parameters) }
    }

    # Run the default assignment in either sequence if TARGETDIR is still empty.
    # Type 51 drops the FirstSequence flag emitted by the Visual Studio builder.
    $actionType = Invoke-MsiQuery 'SELECT `Type` FROM `CustomAction` WHERE `Action` = ''DIRCA_TARGETDIR''' -ReadValue
    if ($actionType -notin '307', '51') { throw "Unexpected DIRCA_TARGETDIR action type: $actionType" }
    Invoke-MsiQuery 'UPDATE `CustomAction` SET `Type` = 51 WHERE `Action` = ''DIRCA_TARGETDIR'''

    # Allow reinstalling/upgrading the same ProductVersion (<= current) and only block strictly newer (> current).
    # Attributes is part of the Upgrade table primary key in MSI, so rows must be replaced (delete + insert).
    # 512 = msidbUpgradeAttributesVersionMaxInclusive; 2 = msidbUpgradeAttributesOnlyDetect (exclusive min).
    $upgradeRows = @()
    $uView = $database.GetType().InvokeMember('OpenView', 'InvokeMethod', $null, $database, @('SELECT `UpgradeCode`, `VersionMin`, `VersionMax`, `Language`, `Attributes`, `Remove`, `ActionProperty` FROM `Upgrade`'))
    try {
        $null = $uView.GetType().InvokeMember('Execute', 'InvokeMethod', $null, $uView, @($null))
        while ($rec = $uView.GetType().InvokeMember('Fetch', 'InvokeMethod', $null, $uView, $null)) {
            try {
                $upgradeRows += [pscustomobject]@{
                    UpgradeCode    = $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, @(1))
                    VersionMin     = $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, @(2))
                    VersionMax     = $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, @(3))
                    Language       = $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, @(4))
                    Attributes     = [int]$rec.GetType().InvokeMember('IntegerData', 'GetProperty', $null, $rec, @(5))
                    Remove         = $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, @(6))
                    ActionProperty = $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, @(7))
                }
            }
            finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($rec) }
        }
    }
    finally {
        $null = $uView.GetType().InvokeMember('Close', 'InvokeMethod', $null, $uView, $null)
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($uView)
    }

    foreach ($row in $upgradeRows) {
        $newAttr = $row.Attributes
        if ($row.ActionProperty -eq 'PREVIOUSVERSIONSINSTALLED') { $newAttr = 512 }
        elseif ($row.ActionProperty -eq 'NEWERPRODUCTFOUND') { $newAttr = 2 }
        if ($newAttr -eq $row.Attributes) { continue }

        Invoke-MsiQuery "DELETE FROM ``Upgrade`` WHERE ``ActionProperty`` = '$($row.ActionProperty)'"
        $ins = $installer.GetType().InvokeMember('CreateRecord', 'InvokeMethod', $null, $installer, @(7))
        try {
            $ins.GetType().InvokeMember('StringData', 'SetProperty', $null, $ins, @(1, $row.UpgradeCode))
            $ins.GetType().InvokeMember('StringData', 'SetProperty', $null, $ins, @(2, $row.VersionMin))
            $ins.GetType().InvokeMember('StringData', 'SetProperty', $null, $ins, @(3, $row.VersionMax))
            $ins.GetType().InvokeMember('StringData', 'SetProperty', $null, $ins, @(4, $row.Language))
            $ins.GetType().InvokeMember('IntegerData', 'SetProperty', $null, $ins, @(5, $newAttr))
            $ins.GetType().InvokeMember('StringData', 'SetProperty', $null, $ins, @(6, $row.Remove))
            $ins.GetType().InvokeMember('StringData', 'SetProperty', $null, $ins, @(7, $row.ActionProperty))
            Invoke-MsiQuery 'INSERT INTO `Upgrade` (`UpgradeCode`, `VersionMin`, `VersionMax`, `Language`, `Attributes`, `Remove`, `ActionProperty`) VALUES (?, ?, ?, ?, ?, ?, ?)' $ins
        }
        finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($ins) }
    }

    $null = $database.GetType().InvokeMember('Commit', 'InvokeMethod', $null, $database, $null)
}
finally {
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($database)
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($installer)
}
