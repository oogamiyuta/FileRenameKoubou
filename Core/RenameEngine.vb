Imports System.Globalization
Imports System.IO
Imports System.Text

''' <summary>
''' プレビュー生成・衝突検出・実行・元に戻すの中核(無料版/有料版共通)。
''' 実行は一時名を経由する2段階方式で、名前の入れ替えや
''' 大文字小文字だけの変更でも壊れない。エラーが1件でもあれば実行しない。
''' </summary>
Public Module RenameEngine

    Private ReadOnly ReservedNames As New HashSet(Of String)(
        {"CON", "PRN", "AUX", "NUL", "CLOCK$",
         "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
         "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
         "COM¹", "COM²", "COM³", "LPT¹", "LPT²", "LPT³"},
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
                    Case RenameMode.Template
                        newBase = ExpandTemplate(rule.TemplateText, path, rule, i)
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
                item.BlockedReason = item.Note
            End Try
            items.Add(item)
        Next

        If (rule.Mode = RenameMode.DateTime OrElse rule.Mode = RenameMode.Template) AndAlso
           rule.AutoNumberOnDuplicate Then
            ApplyAutoNumber(items)
        End If
        ValidatePlan(items)
        Return items
    End Function


    ''' <summary>
    ''' テンプレート置換。使える置換子:
    ''' {seq} {seq:001}(桁数) / {name}(元の名前) {ext}(拡張子・ドットなし)
    ''' {parent}(親フォルダ名) / {modified} {modified:yyyyMMdd}(更新日時)
    ''' {created} {created:yyyyMMdd}(作成日時) / {today} {today:yyyyMMdd}
    ''' {{ と }} は波括弧そのもの。未知の置換子・閉じ忘れは FormatException。
    ''' 拡張子は呼び出し側で自動で付ける。
    ''' </summary>
    Public Function ExpandTemplate(template As String, sourcePath As String,
                                   rule As RenameRule, index As Integer) As String
        If String.IsNullOrWhiteSpace(template) Then
            Throw New FormatException("テンプレートが空です")
        End If
        Dim oldBase = Path.GetFileNameWithoutExtension(sourcePath)
        Dim ext = Path.GetExtension(sourcePath)
        If ext.StartsWith(".") Then ext = ext.Substring(1)
        Dim parentDir = Path.GetDirectoryName(Path.GetFullPath(sourcePath))
        Dim parent = If(parentDir Is Nothing, "", Path.GetFileName(parentDir))
        Dim sb As New StringBuilder()
        Dim i As Integer = 0
        While i < template.Length
            Dim c = template(i)
            If c = "{"c Then
                If i + 1 < template.Length AndAlso template(i + 1) = "{"c Then
                    sb.Append("{"c) : i += 2 : Continue While
                End If
                Dim closeIdx = template.IndexOf("}"c, i + 1)
                If closeIdx < 0 Then
                    Throw New FormatException("テンプレートの } が閉じていません")
                End If
                Dim inner = template.Substring(i + 1, closeIdx - i - 1).Trim()
                sb.Append(ExpandPlaceholder(inner, sourcePath, rule, index,
                                            oldBase, ext, parent))
                i = closeIdx + 1
            ElseIf c = "}"c Then
                If i + 1 < template.Length AndAlso template(i + 1) = "}"c Then
                    sb.Append("}"c) : i += 2
                Else
                    Throw New FormatException("テンプレートの } に対応する { がありません")
                End If
            Else
                sb.Append(c) : i += 1
            End If
        End While
        Return sb.ToString()
    End Function

    Private Function ExpandPlaceholder(inner As String, sourcePath As String,
                                       rule As RenameRule, index As Integer,
                                       oldBase As String, ext As String,
                                       parent As String) As String
        Dim colon = inner.IndexOf(":"c)
        Dim key = If(colon >= 0, inner.Substring(0, colon), inner).
            Trim().ToLowerInvariant()
        Dim arg = If(colon >= 0, inner.Substring(colon + 1).Trim(), "")
        Select Case key
            Case "seq", "index"
                Dim num = rule.StartNumber + index * rule.StepNumber
                Dim digits = rule.Digits
                If arg <> "" Then
                    Dim parsed As Integer
                    If arg.Length > 1 AndAlso arg.StartsWith("0") AndAlso
                       arg.All(Function(ch) Char.IsDigit(ch)) Then
                        ' {seq:001} のような書式指定は長さが桁数
                        digits = arg.Length
                    ElseIf Integer.TryParse(arg, parsed) AndAlso parsed >= 1 AndAlso
                           parsed <= 18 Then
                        digits = parsed
                    Else
                        Throw New FormatException(
                            $"seq の桁数指定が不正です: {{{inner}}}")
                    End If
                End If
                If num >= 0 AndAlso digits > 0 Then
                    Return num.ToString("D" & digits.ToString(),
                                        CultureInfo.InvariantCulture)
                End If
                Return num.ToString(CultureInfo.InvariantCulture)
            Case "name", "original"
                If arg <> "" Then Throw UnknownPlaceholder(inner)
                Return oldBase
            Case "ext"
                If arg <> "" Then Throw UnknownPlaceholder(inner)
                Return ext
            Case "parent"
                If arg <> "" Then Throw UnknownPlaceholder(inner)
                Return parent
            Case "modified", "created", "today"
                Dim dt As DateTime
                If key = "modified" Then
                    dt = File.GetLastWriteTime(sourcePath)
                ElseIf key = "created" Then
                    dt = File.GetCreationTime(sourcePath)
                Else
                    dt = DateTime.Today
                End If
                Dim fmt = If(arg = "", "yyyyMMdd", arg)
                Try
                    Return dt.ToString(fmt, CultureInfo.InvariantCulture)
                Catch ex As FormatException
                    Throw New FormatException(
                        $"日付の書式が不正です: {{{inner}}}")
                End Try
            Case Else
                Throw UnknownPlaceholder(inner)
        End Select
    End Function

    Private Function UnknownPlaceholder(inner As String) As FormatException
        Return New FormatException(
            $"使えないテンプレート置換子です: {{{inner}}}" &
            "(seq/name/ext/parent/modified/created/today が使えます)")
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

        Dim sourceCounts As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        For Each item In items
            Dim n As Integer = 0
            sourceCounts.TryGetValue(item.SourcePath, n)
            sourceCounts(item.SourcePath) = n + 1
        Next

        For Each item In items
            item.Message = ""
            If item.BlockedReason <> "" Then
                item.Status = PlanStatus.Error
                item.Message = item.BlockedReason
                Continue For
            End If
            If sourceCounts(item.SourcePath) >= 2 Then
                item.Status = PlanStatus.Error
                item.Message = "同じファイルが重複して含まれています"
                Continue For
            End If
            If Directory.Exists(item.SourcePath) Then
                item.Status = PlanStatus.Error
                item.Message = "フォルダはリネーム対象にできません"
                Continue For
            End If
            If Not File.Exists(item.SourcePath) Then
                item.Status = PlanStatus.Error
                item.Message = "元のファイルが見つかりません"
                Continue For
            End If
            If item.IsChanged AndAlso item.TargetPath.Length >= 260 Then
                item.Status = PlanStatus.Error
                item.Message = "変更後のパスが長すぎます(260文字未満にしてください)"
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
        If newName.StartsWith(" ") OrElse newName.EndsWith(".") OrElse
           newName.EndsWith(" ") Then
            Return "先頭の空白や末尾のピリオド・空白は使えません"
        End If
        For Each c In newName
            If Char.IsControl(c) Then
                Return "制御文字は使えません"
            End If
        Next
        For Each c In Path.GetInvalidFileNameChars()
            If newName.IndexOf(c) >= 0 Then Return $"使えない文字が含まれています: {c}"
        Next
        Dim base = Path.GetFileNameWithoutExtension(newName)
        If String.IsNullOrWhiteSpace(base) Then Return "拡張子の前の名前が空です"
        If base.EndsWith(".") OrElse base.EndsWith(" ") Then
            Return "拡張子の前の末尾にピリオドや空白は使えません"
        End If
        ' CON.txt / con .txt / CON. のような形も予約名として止める
        Dim reservedKey = base.TrimEnd("."c, " "c)
        If ReservedNames.Contains(reservedKey) Then
            Return $"予約名は使えません: {reservedKey}"
        End If
        Return ""
    End Function

    ''' <summary>
    ''' プレビュー通りに実行する。実行直前に再検証し、エラーがあれば何も変更しない。
    ''' 履歴がある場合は移動前に executing 状態で保存するので、途中失敗や
    ''' 強制終了の後でも履歴から元に戻せる。履歴を保存できなければ実行しない。
    ''' </summary>
    Public Function Execute(items As List(Of RenamePlanItem),
                            history As HistoryStore) As ExecuteResult
        ValidatePlan(items)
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

        Dim entry As New HistoryEntry With {
            .TimestampText = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            .State = "executing"}
        For Each it In changed
            entry.Items.Add(New HistoryItem With {
                .OldPath = it.SourcePath, .NewPath = it.TargetPath,
                .TempPath = MakeTempPath(it.SourcePath)})
        Next

        If history IsNot Nothing Then
            Try
                history.Add(entry)
            Catch ex As Exception
                Return New ExecuteResult With {
                    .Success = False,
                    .Message = "履歴を保存できないため実行しませんでした" &
                               $"(元に戻せなくなるのを防ぐため)。{vbLf}{ex.Message}"}
            End Try
        End If

        Dim moves = entry.Items.Select(
            Function(it) (it.OldPath, it.NewPath, it.TempPath)).ToList()
        Dim err = TwoPhaseMove(moves)
        If err <> "" Then
            entry.State = "partial"
            Dim note = SaveHistoryNote(history)
            Return New ExecuteResult With {
                .Success = False, .Entry = entry,
                .Message = "途中で失敗しました。履歴に途中失敗として記録したので、" &
                           "「選んだ履歴を元に戻す」で元の名前に戻せます。" &
                           vbLf & err & note}
        End If

        entry.State = "completed"
        Dim saveNote = SaveHistoryNote(history)
        Return New ExecuteResult With {
            .Success = True, .RenamedCount = changed.Count, .Entry = entry,
            .Message = $"{changed.Count}件のリネームが完了しました。{saveNote}"}
    End Function

    Private Function SaveHistoryNote(history As HistoryStore) As String
        If history Is Nothing Then Return ""
        Try
            history.Save()
            Return ""
        Catch ex As Exception
            Return $"{vbLf}(履歴の保存に失敗しました: {ex.Message})"
        End Try
    End Function

    Private Function MakeTempPath(sourcePath As String) As String
        Dim dir = Path.GetDirectoryName(sourcePath)
        Return Path.Combine(If(dir, ""),
            ".frk-tmp-" & Guid.NewGuid().ToString("N") &
            Path.GetExtension(sourcePath))
    End Function

    ''' <summary>
    ''' 履歴1件を元に戻す。完了済みだけでなく、途中失敗・実行中(executing)で
    ''' ファイルが新名/一時名/旧名のどこにあっても戻せる。
    ''' どこにも無いファイルや、戻し先を別ファイルが占めている場合は何も変更しない。
    ''' </summary>
    Public Function Undo(entry As HistoryEntry, history As HistoryStore) As ExecuteResult
        If entry Is Nothing Then
            Return New ExecuteResult With {.Success = False, .Message = "戻す履歴がありません。"}
        End If
        If entry.Undone Then
            Return New ExecuteResult With {.Success = False, .Message = "この履歴は既に戻し済みです。"}
        End If

        ' 現在地の特定: 新名 -> 一時名 -> 旧名(未移動)の順
        Dim currentPaths As New List(Of String)
        For Each it In entry.Items
            Dim current As String = Nothing
            For Each candidate In {it.NewPath, it.TempPath, it.OldPath}
                If candidate <> "" AndAlso File.Exists(candidate) Then
                    current = candidate
                    Exit For
                End If
            Next
            If current Is Nothing Then
                Return New ExecuteResult With {
                    .Success = False,
                    .Message = $"戻す対象が見つかりません(新名・一時名・旧名のいずれにもありません): {it.NewPath}"}
            End If
            currentPaths.Add(current)
        Next

        Dim currentSet As New HashSet(Of String)(currentPaths,
                                                  StringComparer.OrdinalIgnoreCase)
        For i As Integer = 0 To entry.Items.Count - 1
            Dim it = entry.Items(i)
            If String.Equals(currentPaths(i), it.OldPath,
                             StringComparison.OrdinalIgnoreCase) Then Continue For
            Dim occupied = File.Exists(it.OldPath) OrElse Directory.Exists(it.OldPath)
            If occupied AndAlso Not currentSet.Contains(it.OldPath) Then
                Return New ExecuteResult With {
                    .Success = False,
                    .Message = $"元の場所に同名のファイルがあるため戻せません: {it.OldPath}"}
            End If
        Next

        Dim moves As New List(Of (FromPath As String, ToPath As String, TempPath As String))
        For i As Integer = 0 To entry.Items.Count - 1
            If Not String.Equals(currentPaths(i), entry.Items(i).OldPath,
                                 StringComparison.OrdinalIgnoreCase) Then
                moves.Add((currentPaths(i), entry.Items(i).OldPath,
                           MakeTempPath(currentPaths(i))))
            End If
        Next

        entry.State = "undoing"
        Dim preNote = SaveHistoryNote(history)
        Dim err = TwoPhaseMove(moves)
        If err <> "" Then
            entry.State = "partial"
            Dim note = SaveHistoryNote(history)
            Return New ExecuteResult With {
                .Success = False, .Entry = entry,
                .Message = "元に戻す途中で失敗しました。履歴から再度戻す操作を試せます。" &
                           vbLf & err & note}
        End If

        entry.Undone = True
        entry.State = "completed"
        entry.UndoneAtText = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
        Dim saveNote = SaveHistoryNote(history)
        Return New ExecuteResult With {
            .Success = True, .RenamedCount = entry.Items.Count, .Entry = entry,
            .Message = $"{entry.Items.Count}件を元の名前に戻しました。{preNote}{saveNote}"}
    End Function

    ''' <summary>
    ''' 一時名経由の2段階移動(一時名は呼び出し側で決めて履歴に保存済み)。
    ''' 失敗したら移動済み分を元へ戻そうとするが、戻し切れなかった分も
    ''' 履歴の一時名/新名から追跡できる。成功時は空文字、失敗時はエラー内容。
    ''' </summary>
    Private Function TwoPhaseMove(
            moves As List(Of (FromPath As String, ToPath As String, TempPath As String))) As String
        Dim atTemp As New List(Of (FromPath As String, ToPath As String, TempPath As String))
        Dim atTarget As New List(Of (FromPath As String, ToPath As String, TempPath As String))
        Try
            For Each m In moves
                File.Move(m.FromPath, m.TempPath)
                atTemp.Add(m)
            Next
            For Each m In moves
                File.Move(m.TempPath, m.ToPath)
                atTarget.Add(m)
            Next
            Return ""
        Catch ex As Exception
            For Each m In atTarget
                Try
                    If File.Exists(m.ToPath) AndAlso Not File.Exists(m.FromPath) Then
                        File.Move(m.ToPath, m.FromPath)
                    End If
                Catch
                End Try
            Next
            For Each m In atTemp
                Try
                    If File.Exists(m.TempPath) AndAlso Not File.Exists(m.FromPath) Then
                        File.Move(m.TempPath, m.FromPath)
                    End If
                Catch
                End Try
            Next
            Return ex.Message
        End Try
    End Function

End Module
