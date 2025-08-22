using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DemoAvalonia
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
        }

        private void MainWindow_Loaded(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            MemoryStream? ms = null;
            RTSPFrameCapture.ShowImage = async (bitmap) =>
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    ms?.Dispose();
                    ms = new MemoryStream(bitmap);
                    ms.Seek(0, SeekOrigin.Begin);
                    img.Source = new Bitmap(ms);
                });
            };
            string userName = "aitest";
            string password = "wg123456";
            Task.Run(() => {
                RTSPFrameCapture.Pull($"rtsp://{userName}:{password}@10.21.144.69/media/video1");
            });
        }
    }
}