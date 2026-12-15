Imports System.IO

''' <summary>リネームルールの種類(無料版)。</summary>
Public Enum RenameMode
    Sequence = 0   ' 連番
    Replace = 1    ' 文字列置換
    DateTime = 2   ' 日付(更新日時)
End Enum

''' <summary>リネームルール。拡張子は常に元のものを保持する。</summary>
Public Class RenameRule
    Public Property Mode As RenameMode = RenameMode.Sequence

    ' 連番・日付で共通
    Public Property Prefix As String = ""
    Public Property Suffix As String = ""

    ' 連番
    Public Property StartNumber As Integer = 1
    Public Property StepNumber As Integer = 1
    Public Property Digits As Integer = 3
    Public Property KeepOriginalName As Boolean = False

    ' 置換(拡張子を除く名前部分だけが対象)
    Public Property FindText As String = ""
    Public Property ReplaceText As String = ""
    Public Property CaseSensitive As Boolean = False

    ' 日付
    Public Property DateFormat As String = "yyyyMMdd_HHmmss"
    ''' <summary>日付命名で同名になったら _002 のように連番を付けて避ける。</summary>
    Public Property AutoNumberOnDuplicate As Boolean = True

    Public Function Clone() As RenameRule
        Return New RenameRule With {
            .Mode = Mode, .Prefix = Prefix, .Suffix = Suffix,
            .StartNumber = StartNumber, .StepNumber = StepNumber,
            .Digits = Digits, .KeepOriginalName = KeepOriginalName,
            .FindText = FindText, .ReplaceText = ReplaceText,
            .CaseSensitive = CaseSensitive, .DateFormat = DateFormat,
            .AutoNumberOnDuplicate = AutoNumberOnDuplicate}
    End Function
End Class

Public Enum PlanStatus
    Ok = 0         ' 変更できる
    Unchanged = 1  ' 名前が変わらない
    [Error] = 2    ' 衝突・不正などで変更できない
End Enum

''' <summary>プレビュー1行分(変更前/後と判定)。</summary>
Public Class RenamePlanItem
    Public Property SourcePath As String = ""
    Public Property NewName As String = ""
    Public Property Status As PlanStatus = PlanStatus.Ok
    ''' <summary>判定理由(エラー内容など)。検証で上書きされる。</summary>
    Public Property Message As String = ""
    ''' <summary>補足メモ(検証では消えない)。</summary>
    Public Property Note As String = ""

    Public ReadOnly Property OldName As String
        Get
            Return Path.GetFileName(SourcePath)
        End Get
    End Property

    Public ReadOnly Property FolderPath As String
        Get
            Dim dir = Path.GetDirectoryName(SourcePath)
            Return If(dir, "")
        End Get
    End Property

    Public ReadOnly Property TargetPath As String
        Get
            Return Path.Combine(FolderPath, NewName)
        End Get
    End Property

    Public ReadOnly Property IsChanged As Boolean
        Get
            Return Not String.Equals(OldName, NewName, StringComparison.Ordinal)
        End Get
    End Property
End Class

''' <summary>履歴1件分(1回の実行)。</summary>
Public Class HistoryEntry
    Public Property Id As String = Guid.NewGuid().ToString("N")
    Public Property TimestampText As String = ""
    Public Property Items As New List(Of HistoryItem)
    Public Property Undone As Boolean = False
    Public Property UndoneAtText As String = ""

    Public Overrides Function ToString() As String
        Dim mark = If(Undone, "(戻し済み) ", "")
        Return $"{mark}{TimestampText}  {Items.Count}件"
    End Function
End Class

Public Class HistoryItem
    Public Property OldPath As String = ""
    Public Property NewPath As String = ""
End Class

Public Class ExecuteResult
    Public Property Success As Boolean = False
    Public Property RenamedCount As Integer = 0
    Public Property Message As String = ""
    Public Property Entry As HistoryEntry = Nothing
End Class
