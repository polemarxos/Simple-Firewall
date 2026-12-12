Imports System.Windows.Forms

Namespace SimpleFirewall

    ''' <summary>
    ''' Status bar that reacts to the first click even when the window isn't active. A normal StatusStrip uses that click
    ''' only to activate the window, so clicking the update notice from another app seemed to do nothing.
    ''' </summary>
    Public Class ClickThroughStatusStrip
        Inherits StatusStrip

        Private Const WM_MOUSEACTIVATE As Integer = &H21
        Private Const MA_ACTIVATEANDEAT As Integer = 2
        Private Const MA_ACTIVATE As Integer = 1

        Protected Overrides Sub WndProc(ByRef m As Message)
            MyBase.WndProc(m)
            If m.Msg = WM_MOUSEACTIVATE AndAlso m.Result = New IntPtr(MA_ACTIVATEANDEAT) Then
                m.Result = New IntPtr(MA_ACTIVATE)
            End If
        End Sub
    End Class
End Namespace
