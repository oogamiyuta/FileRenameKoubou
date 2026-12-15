Imports System.IO

''' <summary>
''' プレビュー生成・衝突検出・実行・元に戻すの中核(無料版/有料版共通)。
''' 実行は一時名を経由する2段階方式で、名前の入れ替えや
''' 大文字小文字だけの変更でも壊れない。エラーが1件でもあれば実行しない。
''' </summary>
Public Module RenameEngine

    Private ReadOnly ReservedNames As New HashSet(Of String)(
        {"CON", "PRN", "AUX", "NUL",
         "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
         "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"},
        StringComparer.OrdinalIgnoreCase)

    ''' <summary>対象ファイルを決定的な順序に並べる(重複パスは除く)。</summary>
    Public Function SortFiles(files As IEnumerable(Of String)) As List(Of String)
        Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim result As New List(Of String)
        For Each f In files
            If String.IsNullOrWhiteSpace(f) Then Continue For
            Dim full = Path.GetFullPath(f.Trim())
            If seen.Add(full) Then result.Add(full)
        Next
        result.Sort(StringComparer.OrdinalIgnoreCase)
        Return result
    End Function

    ''' <summary>無料版ルール(連番/置換/日付)でプレビューを作る。ファイルは変更しない。</summary>
    Public Function BuildPreview(files As IEnumerable(Of String), rule As RenameRule) As List(Of RenamePlanItem)
        Dim sorted = SortFiles(files)
        Dim items As New List(Of RenamePlanItem)
        For i As Integer = 0 To sorted.Count - 1
            Dim path = sorted(i)
            Dim oldBase = IO.Path.GetFileNameWithoutExtension(path)
            Dim ext = IO.Path.GetExtension(path)
            Dim item As New RenamePlanItem With {.SourcePath = path}
            Try
                Dim newBase As String
                Select Case rule.Mode
                    Case RenameMode.Replace
                        If rule.FindText = "" Then
                            newBase = oldBase
                            item.Note = "検索文字列が空です"
                        Else
                            Dim cmp = If(rule.CaseSensitive,
                                         StringComparison.Ordinal,
                                         StringComparison.OrdinalIgnoreCase)
                            newBase = oldBase.Replace(rule.FindText, rule.ReplaceText, cmp)
                        End If
                    Case RenameMode.DateTime
                        Dim dt = File.GetLastWriteTime(path)
                        newBase = rule.Prefix & dt.ToString(rule.DateFormat) & rule.Suffix
                    Case Else ' 連番
                        Dim num = rule.StartNumber + i * rule.StepNumber
                        Dim numText = If(num >= 0 AndAlso rule.Digits > 0,
                                         num.ToString("D" & rule.Digits.ToString()),
                                         num.ToString())
                        If rule.KeepOriginalName Then
                            newBase = rule.Prefix & oldBase & "_" & numText & rule.Suffix
                        Else
                            newBase = rule.Prefix & numText & rule.Suffix
                        End If
                End Select
                item.NewName = newBase & ext
            Catch ex As Exception
                item.NewName = IO.Path.GetFileName(path)
                item.Note = "名前を作れませんでした: " & ex.Message
            End Try
            items.Add(item)
        Next

        If rule.Mode = RenameMode.DateTime AndAlso rule.AutoNumberOnDuplicate Then
            ApplyAutoNumber(items)
        End If
        ValidatePlan(items)
        Return items
    End Function

    ''' <summary>
    ''' 同じ変更後パスになるものへ _002, _003... を付けて重複を避ける。
    ''' 先頭の1件は元の名前のまま。既存ファイルとの衝突は避けない(検証でエラーになる)。
    ''' </summary>
    Public Sub ApplyAutoNumber(items As List(Of RenamePlanItem))
        Dim counts As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        For Each item In items
            Dim key = item.TargetPath
            Dim n As Integer = 0
            counts.TryGetValue(key, n)
            n += 1
            counts(key) = n
            If n >= 2 Then
                Dim base = Path.GetFileNameWithoutExtension(item.NewName)
                Dim ext = Path.GetExtension(item.NewName)
                Dim candidate = $"{base}_{n:000}{ext}"
                ' 付けた先も既に使われていたらさらに進める
                While counts.ContainsKey(Path.Combine(item.FolderPath, candidate))
                    n += 1
                    candidate = $"{base}_{n:000}{ext}"
                End While
                counts(Path.Combine(item.FolderPath, candidate)) = 1
                item.NewName = candidate
                item.Note = If(item.Note = "", "同名のため連番を付けました",
                               item.Note & " / 同名のため連番を付けました")
            End If
        Next
    End Sub

    ''' <summary>衝突・不正名・変更なしを判定して Status/Message を設定する。</summary>
    Public Sub ValidatePlan(items As List(Of RenamePlanItem))
        ' 変更後パスの重複(変更されるもの同士)
        Dim targetCounts As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        For Each item In items
            If item.IsChanged Then
                Dim n As Integer = 0
                targetCounts.TryGetValue(item.TargetPath, n)
                targetCounts(item.TargetPath) = n + 1
            End If
        Next
        ' 変更で空く予定の元パス(入れ替え・大文字小文字変更を許可するため)
        Dim movingSources As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each item In items
            If item.IsChanged Then movingSources.Add(item.SourcePath)
        Next

        For Each item In items
            item.Message = ""
            If Not File.Exists(item.SourcePath) Then
                item.Status = PlanStatus.Error
                item.Message = "元のファイルが見つかりません"
                Continue For
            End If
            Dim problem = CheckNewName(item.NewName)
            If problem <> "" Then
                item.Status = PlanStatus.Error
                item.Message = problem
                Continue For
            End If
            If Not item.IsChanged Then
                item.Status = PlanStatus.Unchanged
                item.Message = "変更なし"
                Continue For
            End If
            If targetCounts(item.TargetPath) >= 2 Then
                item.Status = PlanStatus.Error
                item.Message = "変更後の名前が重複しています"
                Continue For
            End If
            Dim targetExists = File.Exists(item.TargetPath) OrElse Directory.Exists(item.TargetPath)
            If targetExists AndAlso Not movingSources.Contains(item.TargetPath) Then
                item.Status = PlanStatus.Error
                item.Message = "同名のファイルが既にあります"
                Continue For
            End If
            item.Status = PlanStatus.Ok
            item.Message = "変更できます"
        Next
    End Sub

    ''' <summary>新しいファイル名そのものの妥当性。問題があれば理由、なければ空文字。</summary>
    Public Function CheckNewName(newName As String) As String
        If String.IsNullOrWhiteSpace(newName) Then Return "名前が空です"
        If newName.Length > 255 Then Return "名前が長すぎます(255文字まで)"
        If newName.EndsWith(".") OrElse newName.EndsWith(" ") Then
            Return "末尾にピリオドや空白は使えません"
        End If
        For Each c In Path.GetInvalidFileNameChars()
            If newName.IndexOf(c) >= 0 Then Return $"使えない文字が含まれています: {c}"
        Next
        Dim base = Path.GetFileNameWithoutExtension(newName)
        If String.IsNullOrWhiteSpace(base) Then Return "拡張子の前の名前が空です"
        If ReservedNames.Contains(base) Then Return $"予約名は使えません: {base}"
        Return ""
    End Function

    ''' <summary>
    ''' プレビュー通りに実行する。エラーがあれば何も変更しない。
    ''' 成功したら履歴へ記録する(history が Nothing なら記録しない)。
    ''' </summary>
    Public Function Execute(items As List(Of RenamePlanItem),
                            history As HistoryStore) As ExecuteResult
        Dim errors = items.Where(Function(it) it.Status = PlanStatus.Error).ToList()
        If errors.Count > 0 Then
            Return New ExecuteResult With {
                .Success = False,
                .Message = $"エラーが{errors.Count}件あるため実行しませんでした。プレビューを確認してください。"}
        End If
        Dim changed = items.Where(Function(it) it.Status = PlanStatus.Ok).ToList()
        If changed.Count = 0 Then
            Return New ExecuteResult With {
                .Success = False, .Message = "変更対象がありません。"}
        End If

        Dim moves = changed.Select(Function(it) (it.SourcePath, it.TargetPath)).ToList()
        Dim err = TwoPhaseMove(moves)
        If err <> "" Then
            Return New ExecuteResult With {
                .Success = False,
                .Message = "途中で失敗したため、できる範囲で元に戻しました。" & vbLf & err}
        End If

        Dim entry As New HistoryEntry With {
            .TimestampText = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")}
        For Each it In changed
            entry.Items.Add(New HistoryItem With {
                .OldPath = it.SourcePath, .NewPath = it.TargetPath})
        Next

        Dim note = ""
        If history IsNot Nothing Then
            Try
                history.Add(entry)
            Catch ex As Exception
                note = $"{vbLf}(履歴の保存に失敗しました: {ex.Message})"
            End Try
        End If
        Return New ExecuteResult With {
            .Success = True, .RenamedCount = changed.Count, .Entry = entry,
            .Message = $"{changed.Count}件のリネームが完了しました。{note}"}
    End Function

    ''' <summary>履歴1件を元に戻す。戻せない状態なら何も変更しない。</summary>
    Public Function Undo(entry As HistoryEntry, history As HistoryStore) As ExecuteResult
        If entry Is Nothing Then
            Return New ExecuteResult With {.Success = False, .Message = "戻す履歴がありません。"}
        End If
        If entry.Undone Then
            Return New ExecuteResult With {.Success = False, .Message = "この履歴は既に戻し済みです。"}
        End If
        Dim newPaths As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each it In entry.Items
            newPaths.Add(it.NewPath)
        Next
        For Each it In entry.Items
            If Not File.Exists(it.NewPath) Then
                Return New ExecuteResult With {
                    .Success = False,
                    .Message = $"戻す対象が見つかりません: {it.NewPath}"}
            End If
            Dim occupied = File.Exists(it.OldPath) OrElse Directory.Exists(it.OldPath)
            If occupied AndAlso Not newPaths.Contains(it.OldPath) AndAlso
               Not String.Equals(it.OldPath, it.NewPath, StringComparison.OrdinalIgnoreCase) Then
                Return New ExecuteResult With {
                    .Success = False,
                    .Message = $"元の場所に同名のファイルがあるため戻せません: {it.OldPath}"}
            End If
        Next

        Dim moves = entry.Items.Select(Function(it) (it.NewPath, it.OldPath)).ToList()
        Dim err = TwoPhaseMove(moves)
        If err <> "" Then
            Return New ExecuteResult With {
                .Success = False,
                .Message = "元に戻す途中で失敗し、できる範囲で復旧しました。" & vbLf & err}
        End If

        entry.Undone = True
        entry.UndoneAtText = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
        Dim note = ""
        If history IsNot Nothing Then
            Try
                history.Save()
            Catch ex As Exception
                note = $"{vbLf}(履歴の保存に失敗しました: {ex.Message})"
            End Try
        End If
        Return New ExecuteResult With {
            .Success = True, .RenamedCount = entry.Items.Count, .Entry = entry,
            .Message = $"{entry.Items.Count}件を元の名前に戻しました。{note}"}
    End Function

    ''' <summary>
    ''' 一時名経由の2段階移動。失敗したら移動済み分を元へ戻そうとする。
    ''' 成功時は空文字、失敗時はエラー内容を返す。
    ''' </summary>
    Private Function TwoPhaseMove(moves As List(Of (FromPath As String, ToPath As String))) As String
        Dim tempPaths As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Dim atTarget As New List(Of (FromPath As String, ToPath As String))
        Try
            For Each m In moves
                Dim dir = Path.GetDirectoryName(m.FromPath)
                Dim temp = Path.Combine(dir,
                    ".frk-tmp-" & Guid.NewGuid().ToString("N") & Path.GetExtension(m.FromPath))
                File.Move(m.FromPath, temp)
                tempPaths(m.FromPath) = temp
            Next
            For Each m In moves
                File.Move(tempPaths(m.FromPath), m.ToPath)
                atTarget.Add(m)
            Next
            Return ""
        Catch ex As Exception
            ' 復旧: 移動先へ行ったもの・一時名のままのものを元の場所へ
            For Each m In atTarget
                Try
                    If File.Exists(m.ToPath) AndAlso Not File.Exists(m.FromPath) Then
                        File.Move(m.ToPath, m.FromPath)
                    End If
                Catch
                End Try
            Next
            For Each m In moves
                Try
                    Dim temp As String = Nothing
                    If tempPaths.TryGetValue(m.FromPath, temp) AndAlso
                       File.Exists(temp) AndAlso Not File.Exists(m.FromPath) Then
                        File.Move(temp, m.FromPath)
                    End If
                Catch
                End Try
            Next
            Return ex.Message
        End Try
    End Function

End Module
