R=refs/v4.5
O="-target:winexe -platform:anycpu -optimize+ -nostdlib -noconfig -win32icon:app.ico -r:$R/mscorlib.dll -r:$R/System.dll -r:$R/System.Core.dll -r:$R/System.Drawing.dll -r:$R/System.Windows.Forms.dll -r:$R/System.Security.dll -r:$R/System.Web.Extensions.dll"
mcs $O -out:LinkMessenger.exe App.cs Net.cs Parts.cs Gifs.cs Update.cs Key.cs && mkdir -p tb && mcs $O -d:TEST -out:tb/LinkMessenger.exe App.cs Net.cs Parts.cs Gifs.cs Update.cs Key.cs
