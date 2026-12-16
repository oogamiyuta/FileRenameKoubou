Imports System.IO

''' <summary>
''' 対象ファイルの取り込み(ドラッグ&ドロップ / エクスプローラーの「送る」 /
''' 引数起動で共通)。ファイルはそのまま、フォルダは直下のファイルへ展開する
''' (有料版のサブフォルダ一括は呼び出し側で再帰展開に差し替える)。
''' 「送る」への登録は現在の実行ファイルへのショートカット作成で行う。
''' </summary>
Public Module PathIntake

    ''' <summary>
    ''' 起動引数から対象パスだけを取り出す。
    ''' --selftest とその値、その他の -- オプションは除く。
    ''' </summary>
    Public Function ParseLaunchArgs(args As String()) As List(Of String)
        Dim result As New List(Of String)
        Dim i As Integer = 0
        While i < args.Length
            Dim a = args(i)
            If a.ToLowerInvariant() = "--selftest" Then
                If i + 1 < args.Length AndAlso Not args(i + 1).StartsWith("--") Then
                    i += 1
                End If
            ElseIf a.StartsWith("--") Then
                ' その他のオプションは対象パスではない
            ElseIf a.Trim() <> "" Then
                result.Add(a)
            End If
            i += 1
        End While
        Return result
    End Function

    ''' <summary>
    ''' 渡されたパス群を対象ファイル一覧へ展開する。
    ''' ファイルはそのまま、フォルダは直下(再帰指定時は配下全部)のファイル。
    ''' 存在しないパスは飛ばし、重複は除く。順序は決定的に並べる。
    ''' </summary>
    Public Function ExpandIntake(paths As IEnumerable(Of String),
                                 Optional recursive As Boolean = False) As List(Of String)
        Dim files As New List(Of String)
        For Each p In paths
            If String.IsNullOrWhiteSpace(p) Then Continue For
            Dim full As String
            Try
                full = Path.GetFullPath(p.Trim().Trim(""""c))
            Catch
                Continue For
            End Try
            If File.Exists(full) Then
                files.Add(full)
            ElseIf Directory.Exists(full) Then
                Try
                    Dim options As New EnumerationOptions With {
                        .RecurseSubdirectories = recursive,
                        .IgnoreInaccessible = True}
                    files.AddRange(Directory.EnumerateFiles(full, "*", options))
                Catch
                    ' 読めないフォルダは飛ばす
                End Try
            End If
        Next
        Return RenameEngine.SortFiles(files)
    End Function

    ''' <summary>既存の対象へ新しいパスを重複なしで足す(後続起動の合流用)。</summary>
    Public Function MergePaths(existing As IEnumerable(Of String),
                               added As IEnumerable(Of String)) As List(Of String)
        Dim all As New List(Of String)(existing)
        all.AddRange(added)
        Return RenameEngine.SortFiles(all)
    End Function

    ' ---------- エクスプローラーの「送る」 ----------

    ''' <summary>「送る」フォルダの場所(%AppData%\Microsoft\Windows\SendTo)。</summary>
    Public Function SendToFolderPath() As String
        Return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "SendTo")
    End Function

    Public Function SendToShortcutPath(shortcutName As String,
                                       Optional sendToFolder As String = Nothing) As String
        Dim folder = If(sendToFolder, SendToFolderPath())
        Return Path.Combine(folder, shortcutName & ".lnk")
    End Function

    Public Function IsSendToRegistered(shortcutName As String,
                                       Optional sendToFolder As String = Nothing) As Boolean
        Return File.Exists(SendToShortcutPath(shortcutName, sendToFolder))
    End Function

    ''' <summary>
    ''' 「送る」に実行ファイルへのショートカットを作る。
    ''' 選択ファイルは引数として渡るので、ParseLaunchArgs で取り込める。
    ''' </summary>
    Public Sub RegisterSendTo(exePath As String, shortcutName As String,
                              Optional sendToFolder As String = Nothing)
        If String.IsNullOrWhiteSpace(exePath) Then
            Throw New ArgumentException("実行ファイルのパスが空です")
        End If
        Dim folder = If(sendToFolder, SendToFolderPath())
        Directory.CreateDirectory(folder)
        Dim shortcutPath = SendToShortcutPath(shortcutName, folder)
        ' WScript.Shell 経由で .lnk を作る(参照追加なしのリフレクション呼び出し)
        Dim shellType = Type.GetTypeFromProgID("WScript.Shell")
        If shellType Is Nothing Then
            Throw New InvalidOperationException("ショートカットを作成できませんでした")
        End If
        Dim shell = Activator.CreateInstance(shellType)
        Try
            Dim shortcut = shellType.InvokeMember(
                "CreateShortcut", Reflection.BindingFlags.InvokeMethod,
                Nothing, shell, {shortcutPath})
            Dim shortcutType = shortcut.GetType()
            shortcutType.InvokeMember("TargetPath",
                Reflection.BindingFlags.SetProperty, Nothing, shortcut, {exePath})
            Dim workDir = Path.GetDirectoryName(exePath)
            shortcutType.InvokeMember("WorkingDirectory",
                Reflection.BindingFlags.SetProperty, Nothing, shortcut,
                {If(workDir, "")})
            shortcutType.InvokeMember("Save",
                Reflection.BindingFlags.InvokeMethod, Nothing, shortcut, Nothing)
        Finally
            If shell IsNot Nothing AndAlso
               Runtime.InteropServices.Marshal.IsComObject(shell) Then
                Runtime.InteropServices.Marshal.ReleaseComObject(shell)
            End If
        End Try
    End Sub

    ''' <summary>「送る」のショートカットを外す。無ければ False。</summary>
    Public Function UnregisterSendTo(shortcutName As String,
                                     Optional sendToFolder As String = Nothing) As Boolean
        Dim shortcutPath = SendToShortcutPath(shortcutName, sendToFolder)
        If Not File.Exists(shortcutPath) Then Return False
        File.Delete(shortcutPath)
        Return True
    End Function

End Module
