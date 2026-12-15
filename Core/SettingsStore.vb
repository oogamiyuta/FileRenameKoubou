Imports System.IO
Imports System.Text
Imports System.Text.Json

''' <summary>画面設定(前回のフォルダとルール)。無料版/有料版共通の場所に保存。</summary>
Public Class AppSettings
    Public Property LastFolder As String = ""
    Public Property Rule As New RenameRule
End Class

Public Module SettingsStore

    Private ReadOnly JsonOptions As New JsonSerializerOptions With {
        .WriteIndented = True}

    Public Function SettingsDirectory() As String
        Return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "FileRenameKoubou")
    End Function

    Public Function SettingsPath() As String
        Return Path.Combine(SettingsDirectory(), "settings.json")
    End Function

    Public Function LoadSettings(Optional filePath As String = Nothing) As AppSettings
        Dim path = If(filePath, SettingsPath())
        Try
            If File.Exists(path) Then
                Dim loaded = JsonSerializer.Deserialize(Of AppSettings)(
                    File.ReadAllText(path, Encoding.UTF8), JsonOptions)
                If loaded IsNot Nothing Then
                    If loaded.Rule Is Nothing Then loaded.Rule = New RenameRule
                    Return loaded
                End If
            End If
        Catch
            ' 壊れていたら既定値で始める
        End Try
        Return New AppSettings
    End Function

    Public Sub SaveSettings(settings As AppSettings, Optional filePath As String = Nothing)
        Dim path = If(filePath, SettingsPath())
        Dim dir = IO.Path.GetDirectoryName(path)
        If dir <> "" Then Directory.CreateDirectory(dir)
        File.WriteAllText(path,
                          JsonSerializer.Serialize(settings, JsonOptions),
                          New UTF8Encoding(False))
    End Sub

End Module
