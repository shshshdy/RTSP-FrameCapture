using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Demo
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
           
        }
        MemoryStream ms;
        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            RTSPFrameCapture.ShowImage = (bitmap) =>
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
                {
                    if (ms != null)
                    {
                        ms.Dispose();
                    }
                    ms = new MemoryStream(bitmap);
                    ms.Seek(0, SeekOrigin.Begin);
                    var bitmap2 = new BitmapImage();
                    bitmap2.BeginInit();
                    bitmap2.CacheOption = BitmapCacheOption.None; // 立即加载
                    bitmap2.StreamSource = ms;
                    bitmap2.EndInit();

                    img.Source = bitmap2;
                });
            };
            string userName = "aitest";
            string password = "wg123456";
            Task.Run(() => {
                RTSPFrameCapture.Pull($"rtsp://{userName}:{password}@10.21.138.82/media/video1");
            });
        }
    }
}