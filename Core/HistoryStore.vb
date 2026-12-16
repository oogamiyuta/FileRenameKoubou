Imports System.IO
Imports System.Text
Imports System.Text.Json

''' <summary>
''' リネーム履歴の保存(JSON)。無料版/有料版で同じ場所を使う。
''' 壊れた履歴ファイルは .corrupt へ退避して空から始める(勝手に消さない)。
''' </summary>
Public Class HistoryStore

    Public Property FilePath As String
    Public Property Entries As New List(Of HistoryEntry)

    Private Shared ReadOnly JsonOptions As New JsonSerializerOptions With {
        .WriteIndented = True}

    Public Sub New(filePath As String)
        Me.FilePath = filePath
    End Sub

    Public Shared Function DefaultPath() As String
        Return Path.Combine(SettingsStore.SettingsDirectory(), "history.json")
    End Function

    Public Shared Function Load(filePath As String) As HistoryStore
        Dim store As New HistoryStore(filePath)
        If Not File.Exists(filePath) Then Return store
        Try
            Dim json = File.ReadAllText(filePath, Encoding.UTF8)
            Dim loaded = JsonSerializer.Deserialize(Of List(Of HistoryEntry))(json, JsonOptions)
            If loaded IsNot Nothing Then store.Entries = loaded
        Catch
            Try
                Dim backup = filePath & ".corrupt-" & DateTime.Now.ToString("yyyyMMdd-HHmmss")
                File.Move(filePath, backup)
            Catch
            End Try
            store.Entries = New List(Of HistoryEntry)
        End Try
        Return store
    End Function

    Public Sub Save()
        Dim dir = Path.GetDirectoryName(FilePath)
        If dir <> "" Then Directory.CreateDirectory(dir)
        Dim json = JsonSerializer.Serialize(Entries, JsonOptions)
        ' 書き込み途中の破損を避けるため一時ファイル経由で置き換える
        Dim temp = FilePath & ".tmp"
        File.WriteAllText(temp, json, New UTF8Encoding(False))
        If File.Exists(FilePath) Then
            File.Replace(temp, FilePath, Nothing)
        Else
            File.Move(temp, FilePath)
        End If
    End Sub

    Public Sub Add(entry As HistoryEntry)
        Entries.Add(entry)
        Save()
    End Sub

    ''' <summary>途中失敗・実行中のまま残った履歴(再起動後の復旧対象)。</summary>
    Public Function RecoverableEntries() As List(Of HistoryEntry)
        Return Entries.Where(
            Function(e) Not e.Undone AndAlso
                        (e.State = "executing" OrElse e.State = "partial" OrElse
                         e.State = "undoing")).ToList()
    End Function

    ''' <summary>まだ戻していない直近の履歴。なければ Nothing。</summary>
    Public Function LatestUndoable() As HistoryEntry
        For i As Integer = Entries.Count - 1 To 0 Step -1
            If Not Entries(i).Undone Then Return Entries(i)
        Next
        Return Nothing
    End Function

End Class
