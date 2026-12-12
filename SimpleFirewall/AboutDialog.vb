Imports System.Diagnostics
Imports System.Drawing
Imports System.Windows.Forms

Namespace SimpleFirewall

    ''' <summary>About: version, who made it, links to GitHub.</summary>
    Public Class AboutDialog
        Inherits Form

        Public Const Author As String = "polemarxos"
        Public Const AuthorUrl As String = "https://github.com/polemarxos"
        Public Const RepoUrl As String = "https://github.com/" & Updater.Repo

        Public Sub New()
            AutoScaleDimensions = New SizeF(96.0F, 96.0F)
            AutoScaleMode = AutoScaleMode.Dpi
            Text = Tr("About Simple Firewall")
            Icon = UiTheme.AppIcon()
            Font = New Font("Segoe UI", 9.0F)
            Tag = "card"
            FormBorderStyle = FormBorderStyle.FixedDialog
            MaximizeBox = False
            MinimizeBox = False
            ShowInTaskbar = False
            StartPosition = FormStartPosition.CenterParent
            ClientSize = New Size(440, 330)

            Dim pic As New PictureBox() With {.Location = New Point(24, 24), .Size = New Size(64, 64),
                                              .SizeMode = PictureBoxSizeMode.Zoom}
            Try
                pic.Image = New Icon(UiTheme.AppIcon(), 64, 64).ToBitmap()
            Catch
            End Try

            Dim lblName As New Label() With {.Text = "Simple Firewall", .Font = New Font("Segoe UI Semibold", 16.0F),
                                             .AutoSize = True, .Location = New Point(104, 24)}
            Dim lblVersion As New Label() With {.Text = Tr("Version {0}", Updater.CurrentVersion().ToString(3)), .Tag = "muted",
                                                .AutoSize = True, .Location = New Point(106, 60)}
            Dim lblWhat As New Label() With {
                .Text = Tr("A simple front-end for Windows Defender Firewall. It asks you before new apps go online."),
                .Location = New Point(24, 106), .Size = New Size(392, 40)}

            Dim lblBy As New Label() With {.Text = Tr("Made by"), .Tag = "muted", .AutoSize = True, .Location = New Point(24, 158)}
            Dim lnkAuthor As New LinkLabel() With {.Text = Author, .AutoSize = True, .Location = New Point(150, 158)}
            AddHandler lnkAuthor.LinkClicked, Sub() OpenUrl(AuthorUrl)

            Dim lblGit As New Label() With {.Text = "GitHub", .Tag = "muted", .AutoSize = True, .Location = New Point(24, 184)}
            Dim lnkRepo As New LinkLabel() With {.Text = RepoUrl.Replace("https://", ""), .AutoSize = True, .Location = New Point(150, 184)}
            AddHandler lnkRepo.LinkClicked, Sub() OpenUrl(RepoUrl)

            Dim lblIssues As New Label() With {.Text = Tr("Found a problem?"), .Tag = "muted", .AutoSize = True, .Location = New Point(24, 210)}
            Dim lnkIssues As New LinkLabel() With {.Text = Tr("Report it on GitHub"), .AutoSize = True, .Location = New Point(150, 210)}
            AddHandler lnkIssues.LinkClicked, Sub() OpenUrl(RepoUrl & "/issues")

            Dim lblLicense As New Label() With {.Text = Tr("Free and open source, MIT license. © 2026 {0}", Author), .Tag = "muted",
                                                .AutoSize = True, .Location = New Point(24, 244)}

            Dim btnOk As New Button() With {.Text = "OK", .Width = 100, .Location = New Point(316, 280)}
            UiTheme.StyleButton(btnOk, ButtonKind.Primary)
            AddHandler btnOk.Click, Sub() Close()
            AcceptButton = btnOk
            CancelButton = btnOk

            Controls.AddRange({pic, lblName, lblVersion, lblWhat, lblBy, lnkAuthor, lblGit, lnkRepo, lblIssues, lnkIssues, lblLicense, btnOk})
            UiTheme.Apply(Me)
        End Sub

        ''' <summary>
        ''' Opens a link through Explorer, so the browser starts as you and not with this app's administrator rights.
        ''' </summary>
        Private Shared Sub OpenUrl(url As String)
            Try
                Process.Start(New ProcessStartInfo("explorer.exe", """" & url & """") With {.UseShellExecute = False})
            Catch ex As Exception
                Log.Write("Could not open " & url, ex)
            End Try
        End Sub

        Protected Overrides Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            UiTheme.FitToScreen(Me)
        End Sub
    End Class
End Namespace
