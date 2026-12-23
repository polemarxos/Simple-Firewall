Imports System.Collections.Generic
Imports Xunit

Namespace SimpleFirewall.Tests

    Public Class ChangedProgramTests

        <Fact>
        Public Sub ChangedProgram_AnswerCoversIncomingToo()
            ' a rebuilt program had Allow rules both ways: allowing the new file must allow incoming again
            Dim info As New ConnectionInfo With {.Path = "C:\x\app.exe", .Inbound = False,
                                                 .BlockedDirections = New List(Of Boolean) From {False, True}}
            Dim dirs = info.DecisionDirections(False)
            Assert.Equal(2, dirs.Count)
            Assert.Contains(True, dirs)
            Assert.Contains(False, dirs)
        End Sub

        <Fact>
        Public Sub ChangedProgram_OnlyIncomingBlocked()
            Dim info As New ConnectionInfo With {.Path = "C:\x\app.exe", .Inbound = True,
                                                 .BlockedDirections = New List(Of Boolean) From {True}}
            Assert.Equal(New List(Of Boolean) From {True}, info.DecisionDirections(False))
        End Sub

        <Fact>
        Public Sub NormalPopup_OneDirectionUnlessBoth()
            Dim info As New ConnectionInfo With {.Path = "C:\x\app.exe", .Inbound = True}
            Assert.Equal(New List(Of Boolean) From {True}, info.DecisionDirections(False))
            Assert.Equal(New List(Of Boolean) From {True, False}, info.DecisionDirections(True))
        End Sub

    End Class

End Namespace
