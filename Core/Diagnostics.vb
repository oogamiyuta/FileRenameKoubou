Imports System.IO
Imports System.Text

Public Module Diagnostics

    Public Function SaveCrashLog(ex As Exception) As String
        Try
            Dim dir = Path.Combine(SettingsStore.SettingsDirectory(), "logs")
            Directory.CreateDirectory(dir)
            Dim logPath = Path.Combine(dir, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}.log")
            Dim sb As New StringBuilder()
            sb.AppendLine($"日時: {DateTime.Now:yyyy-MM-dd HH:mm:ss}")
            sb.AppendLine($"版: {EditionGate.DisplayName}")
            sb.AppendLine(ex.ToString())
            File.WriteAllText(logPath, sb.ToString(), Encoding.UTF8)
            Return logPath
        Catch
            Return ""
        End Try
    End Function

End Module
