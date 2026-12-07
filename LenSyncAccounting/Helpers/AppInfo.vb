Imports System.Reflection

''' <summary>
''' The product's own name and version (LenSync). The STUDIO's name, logo and address are
''' separate and come from the studio_settings table, never from here.
''' </summary>
Public NotInheritable Class AppInfo

    Private Sub New()
    End Sub

    Public Const ProductName As String = "LenSync"
    Public Const ProductSubtitle As String = "Accounting Management System"
    Public Const ProductTitle As String = ProductName & " — " & ProductSubtitle

    Private Shared _logo As Image
    Private Shared _icon As Icon

    ''' <summary>The LenSync logo (aperture with a gold arc), transparent PNG. Shared: never dispose it.</summary>
    Public Shared ReadOnly Property Logo As Image
        Get
            If _logo Is Nothing Then
                Using s = Assembly.GetExecutingAssembly().GetManifestResourceStream("LenSyncAccounting.lensync-logo.png")
                    _logo = New Bitmap(Image.FromStream(s))   ' copy, so the stream can close
                End Using
            End If
            Return _logo
        End Get
    End Property

    ''' <summary>The LenSync window / taskbar icon. Shared: never dispose it.</summary>
    Public Shared ReadOnly Property AppIcon As Icon
        Get
            If _icon Is Nothing Then
                Using s = Assembly.GetExecutingAssembly().GetManifestResourceStream("LenSyncAccounting.lensync.ico")
                    _icon = New Icon(s)
                End Using
            End If
            Return _icon
        End Get
    End Property

    ''' <summary>Draws the logo into <paramref name="r"/> at the given opacity (0–1), high quality.</summary>
    Public Shared Sub DrawLogo(g As Graphics, r As RectangleF, Optional opacity As Single = 1.0F)
        Dim oldMode = g.InterpolationMode
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic
        If opacity >= 0.999F Then
            g.DrawImage(Logo, r)
        Else
            Using ia As New Imaging.ImageAttributes()
                ia.SetColorMatrix(New Imaging.ColorMatrix() With {.Matrix33 = Math.Max(0.0F, opacity)})
                Dim pts As PointF() = {r.Location, New PointF(r.Right, r.Top), New PointF(r.Left, r.Bottom)}
                g.DrawImage(Logo, pts, New RectangleF(0, 0, Logo.Width, Logo.Height), GraphicsUnit.Pixel, ia)
            End Using
        End If
        g.InterpolationMode = oldMode
    End Sub

    Public Shared ReadOnly Property Version As String
        Get
            Dim v As Version = Assembly.GetExecutingAssembly().GetName().Version
            Return $"{v.Major}.{v.Minor}.{v.Build}"
        End Get
    End Property

End Class
