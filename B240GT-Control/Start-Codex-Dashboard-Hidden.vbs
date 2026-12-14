Option Explicit
Dim shell, fileSystem, folder, command
Set shell = CreateObject("WScript.Shell")
Set fileSystem = CreateObject("Scripting.FileSystemObject")
folder = fileSystem.GetParentFolderName(WScript.ScriptFullName)
command = Chr(34) & folder & "\B240GT-Control.exe" & Chr(34) & " --dashboard"
shell.Run command, 0, False
