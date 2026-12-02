using NLog;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using 小玩意.ViewModel;

namespace 小玩意
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private static readonly Logger logger = LogManager.GetCurrentClassLogger();

        private static Mutex _mutex = null;
        private const string MutexName = "Global\\YourUniqueAppMutexName";
        // 引入Windows API函数
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern int RegisterWindowMessage(string lpString);

        private const int SW_RESTORE = 9;
        private static int WM_SHOWME;

        private void Application_Startup(object sender, StartupEventArgs e)
        {
            // 作用：在做任何事之前装上全局异常兜底。
            // 目的：WPF 默认遇到未捕获异常直接关闭进程，产线上一个空引用就能让整条线停摆，
            //      而现场人员只看到"程序突然没了"，连日志都没有。
            //      注册放在最前面，连单实例判断、配置加载阶段出错也能留下记录。
            RegisterGlobalExceptionHandlers();

            // 注册自定义窗口消息
            WM_SHOWME = RegisterWindowMessage("WM_SHOWME_" + MutexName);

            // 尝试创建互斥体
            bool createdNew;
            _mutex = new Mutex(true, MutexName, out createdNew);

            if (!createdNew)
            {
                // 互斥体已存在，说明程序已在运行
                MessageBox.Show("应用程序已经在运行中！", "提示",
                                MessageBoxButton.OK, MessageBoxImage.Information);
                // 查找并激活已运行的实例
                Process current = Process.GetCurrentProcess();
                foreach (Process process in Process.GetProcessesByName(current.ProcessName))
                {
                    if (process.Id != current.Id)
                    {
                        // 发送自定义消息给已运行的实例
                        IntPtr hWnd = process.MainWindowHandle;
                        if (hWnd != IntPtr.Zero)
                        {
                            // 激活窗口
                            PostMessage(hWnd, WM_SHOWME, IntPtr.Zero, IntPtr.Zero);
                            SetForegroundWindow(hWnd);
                            ShowWindow(hWnd, SW_RESTORE);
                        }
                        break;
                    }
                }

                // 立即关闭应用程序
                Shutdown();
                return;
            }

            // 只有单实例运行时才创建主窗口
            MainWindow mainWindow = new MainWindow();
            mainWindow.Show();
        }
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wparam, IntPtr lparam);

        #region 全局异常兜底

        /// <summary>
        /// 注册三类全局异常处理。
        /// 作用：把界面线程、后台线程、未观察任务这三条通道上的异常都接到日志里。
        /// 目的：这三类异常来源不同，默认行为也不同——界面线程会让程序直接退出，
        ///      后台线程连提示都没有，未 await 的 Task 只在 GC 时静默丢弃。
        ///      不逐类接管，就会出现"程序莫名消失，日志里什么都没有"。
        /// </summary>
        private void RegisterGlobalExceptionHandlers()
        {
            // 界面线程：可以拦下来，让程序继续跑
            DispatcherUnhandledException += OnDispatcherUnhandledException;

            // 非界面线程：CLR 会强制终止进程，只能记录现场
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

            // 未观察的 Task 异常：默认静默丢弃，这里标记为已观察并记录
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            logger.Info("全局异常处理已注册");
        }

        /// <summary>
        /// 界面线程未处理异常。
        /// 作用：记日志、弹提示，并标记为已处理让程序继续运行。
        /// 目的：产线设备上位机因为一次空引用就整体退出，代价远大于"带着一个错误继续跑"；
        ///      提示是有必要的，否则界面看起来正常、实际状态已经不对了。
        /// </summary>
        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            logger.Error(e.Exception, "界面线程未处理异常");

            try
            {
                ErrorViewModel.Errornotice($"程序出现异常，已记录日志：{e.Exception.Message}", true, 1);
            }
            catch
            {
                // 作用：弹窗自身失败时退化到系统消息框。
                // 目的：异常发生在主窗口创建之前时，自定义弹窗没有可依附的窗口，会二次抛出；
                //      这里必须保证"报错"这个动作本身不会再引发一个新的崩溃。
                MessageBox.Show(e.Exception.Message, "程序异常", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            // 标记为已处理：不设置的话 WPF 仍会关闭进程，前面的提示等于白弹
            e.Handled = true;
        }

        /// <summary>
        /// 非界面线程未处理异常。
        /// 作用：记录日志。
        /// 目的：这类异常拦不住（CLR 会强制终止进程），至少要在日志里留下完整堆栈，
        ///      否则现场只能看到"程序突然没了"，无从判断是哪个线程出的问题。
        /// </summary>
        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            logger.Fatal(e.ExceptionObject as Exception, $"应用域未处理异常，进程即将终止：IsTerminating={e.IsTerminating}");
        }

        /// <summary>
        /// 未被观察的 Task 异常。
        /// 作用：记录日志并标记为已观察，避免进程被终止。
        /// 目的：项目里有多处 Task.Factory.StartNew / Task.Run 起的长驻循环，
        ///      如果循环体抛异常而没人 await，默认只会在 GC 时静默丢弃——
        ///      表现就是"某个功能悄悄不工作了"，日志里一个字都没有。
        /// </summary>
        private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            logger.Error(e.Exception, "后台任务出现未观察异常");
            e.SetObserved();
        }

        #endregion

        private void Application_Exit(object sender, ExitEventArgs e)
        {
            // 释放互斥体
            if (_mutex != null)
            {
                _mutex.ReleaseMutex();
                _mutex.Dispose();
                _mutex = null;
            }
        }
    }

}
