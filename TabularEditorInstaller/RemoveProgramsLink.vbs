' VBScript.
Set Shell = CreateObject("WScript.Shell")
Set FSO = CreateObject("Scripting.FileSystemObject")

path = Shell.SpecialFolders("Programs") & "\Tabular Editor Next\Tabular Editor Next.lnk"
If FSO.FileExists(path) Then
	FSO.DeleteFile path
	FSO.DeleteFolder Shell.SpecialFolders("Programs") & "\Tabular Editor Next"
End If

path = Shell.SpecialFolders("AllUsersPrograms") & "\Tabular Editor Next\Tabular Editor Next.lnk"
If FSO.FileExists(path) Then
	FSO.DeleteFile path
	FSO.DeleteFolder Shell.SpecialFolders("AllUsersPrograms") & "\Tabular Editor Next"
End If