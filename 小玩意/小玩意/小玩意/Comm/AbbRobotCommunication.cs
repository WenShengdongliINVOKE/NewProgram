using ABB.Robotics.Controllers;
using ABB.Robotics.Controllers.Discovery;
using ABB.Robotics.Controllers.IOSystemDomain;
using ABB.Robotics.Controllers.MotionDomain;
using ABB.Robotics.Controllers.RapidDomain;
using NLog;
using System.Collections.ObjectModel;
using System.Windows;
using 小玩意.Model;
using 小玩意.ViewModel;

namespace 小玩意
{
    /// <summary>
    /// 注意，此类使用时初始化一次即可，所有的机器人对象都会存储在 ControllerInfo 字段中 使用ConnRobot 方法传入下标连接需要连接的机器人 
    /// </summary>
    internal class AbbRobotCommunication
    { /// <summary>
      /// 编号
      /// </summary>
        public int? Id { get; set; }
        /// <summary>
        /// 系统名称
        /// </summary>
        public string? SystemName { get; set; }
        /// <summary>
        /// 系统版本
        /// </summary>
        public string? SystemVersion { get; set; }
        /// <summary>
        /// IP地址
        /// </summary>
        public string? IpAddress { get; set; }
        /// <summary>
        /// 是否为虚拟机
        /// </summary>
        public bool? IsVirtual { get; set; }
        /// <summary>
        /// x坐标
        /// </summary>
        public double X;
        /// <summary>
        /// y坐标
        /// </summary>
        public double Y;
        /// <summary>
        /// z坐标
        /// </summary>
        public double Z;
        /// <summary>
        /// 日志
        /// </summary>
        private static readonly Logger logger = LogManager.GetCurrentClassLogger();
        public static ABB.Robotics.Controllers.RapidDomain.Task? tRob1;//
        public static List<ABB.Robotics.Controllers.RapidDomain.Task>? TRobt = [];
        /// <summary>
        /// GetABBRobot方法扫描到的机器人对象 
        /// </summary>
        private Controller? controller;
        /// <summary>
        ///  所有扫描到的机器人对象 此对象仅为  GetAllAbbRobotDataValue 方法使用
        /// </summary>
        private List<Controller>? listcontroller = new List<Controller>();
        /// <summary>
        /// 机器人数量
        /// </summary>
        public int count { get; set; }
        /// <summary>
        /// 扫描到的机器人队列，调用 Scan() 之后才有内容
        /// </summary>
        public ControllerInfo[] controllerInfo = Array.Empty<ControllerInfo>();

        /// <summary>
        /// 初始化通讯对象。
        /// 作用：只做字段初始化，不扫描也不连接。
        /// 目的：原来这个构造函数会扫描整个局域网并调用 ConnAllRobot 把**所有**机器人一次连上——
        ///      new 一个"通讯对象"顺手把现场所有控制器都占了连接，调用方既控制不了时机，
        ///      界面上也没有机会显示"正在扫描"或让操作员选一台再连。
        ///      扫描与连接改为由调用方显式触发。
        /// </summary>
        public AbbRobotCommunication()
        {
        }

        /// <summary>
        /// 扫描局域网内的 ABB 控制器。
        /// 作用：执行一次网络扫描，把结果存进 controllerInfo 并返回。
        /// 目的：扫描要发广播、等应答，耗时从几百毫秒到几秒不等，必须由调用方决定何时执行，
        ///      才好据此在界面上给出"正在扫描"的反馈，避免列表长时间空白让人以为程序卡死。
        /// </summary>
        /// <returns>扫描到的控制器数组；失败或没扫到时为空数组</returns>
        public ControllerInfo[] Scan()
        {
            controllerInfo = ScanControllers();
            count = controllerInfo.Length;

            logger.Info($"扫描完成，共发现 {count} 台 ABB 控制器");
            return controllerInfo;
        }

        /// <summary>当前是否有已连接的控制器</summary>
        public bool IsConnected => controller?.Connected == true;

        /// <summary>当前已连接的控制器名称；未连接时为空</summary>
        public string ConnectedName => controller?.Name ?? string.Empty;

        /// <summary>
        /// 连接指定名称的机器人。
        /// 作用：按控制器名称建立会话并登录，把该控制器设为当前操作对象。
        /// 目的：扫描只是"发现"，真正读写 RAPID 变量前必须建立会话并登录；
        ///      名称来自扫描结果中的 ControllerInfo.Name，不能用 IP 代替——
        ///      同一控制器可能有多个系统名，SDK 按名称区分。
        /// </summary>
        /// <param name="name">控制器名称，取自扫描结果的 Name 字段</param>
        /// <returns>是否连接成功</returns>
        public bool ConnRobot(string name)
        {
            ControllerInfo? info = controllerInfo.FirstOrDefault(o => o.Name == name);

            if (info is null)
            {
                // 名称对不上说明界面上的列表和当前扫描结果已经不同步（例如重新扫描后列表没刷新），
                // 这时候去 Connect(null) 会在 SDK 内部抛异常，先挡掉
                logger.Warn($"未找到名为「{name}」的控制器，无法连接");
                return false;
            }

            try
            {
                // 作用：先释放上一个会话。
                // 目的：同时持有多个控制器连接会占用控制器侧的连接数，
                //      切换几次之后新连接会被直接拒绝。SDK 里释放要走 Logoff + Dispose，
                //      没有独立的 Disconnect 方法。
                if (controller is not null)
                {
                    try
                    {
                        if (controller.Connected) controller.Logoff();
                        controller.Dispose();
                    }
                    catch (Exception ex)
                    {
                        // 释放旧连接失败不该阻断新连接，记一条日志继续
                        logger.Warn(ex, "释放上一个机器人连接时出错，已忽略");
                    }

                    controller = null;
                }

                controller = Controller.Connect(info, ConnectionType.Standalone, false);

                if (controller is null || !controller.Connected)
                {
                    logger.Warn($"连接机器人 {name} 失败：控制器未进入已连接状态");
                    return false;
                }

                controller.Logon(UserInfo.DefaultUser);

                // 作用：单独 try 住取任务这一步。
                // 目的：不是每个系统都有 T_ROB1（多任务系统可能叫别的名字），
                //      取不到任务不该判定为"连接失败"——连接本身是成功的，只是没有默认任务。
                try
                {
                    tRob1 = controller.Rapid.GetTask("T_ROB1");
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"机器人 {name} 已连接，但未取到 T_ROB1 任务");
                }

                logger.Info($"机器人：{controller.Name} 连接成功");
                return true;
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"连接机器人 {name} 失败");
                return false;
            }
        }

        /// <summary>
        /// 连接所有机器人
        /// </summary>
        /// <returns></returns>
        public bool ConnAllRobot()
        {
            foreach (var item in controllerInfo)
            {
                listcontroller.Add(Controller.Connect(item, ConnectionType.Standalone, false));
            }
            //controller = Controller.Connect(controllerInfo[index], ConnectionType.Standalone, false);
            if (listcontroller != null)
            {
                try
                {
                    foreach (var item in listcontroller)
                    {
                        if (item.Connected == true)
                        {
                            item.Logon(UserInfo.DefaultUser);
                            TRobt.Add(tRob1 = item.Rapid.GetTask("T_ROB1"));
                            logger.Info($"机器人:{item.Name} 连接成功");
                            //continue;
                        }
                        //return false;
                    }
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"连接机器人失败");
                    //TODO: 此处需要增加日志
                    //throw;
                }
            }
            return false;


        }


        // public static ABB.Robotics.Controllers.RapidDomain.Task tRob1 = null;//
        //  public static NetworkScanner scanner = new NetworkScanner();
        // public static Controller controller =new Controller();
        //public static ControllerInfoCollection controllers = new ControllerInfoCollection();
        //此对象是一个数组  每项中信息可能有用的是如下几类：
        //1，IP地址 2，系统名称 3，控制器名称 4，版本 5，标识码 6，是否为虚拟机



        /// <summary>
        /// 扫描局域网内的 ABB 控制器。
        /// 作用：调用 SDK 的 NetworkScanner 找同一网段内的控制器，返回其信息数组。
        /// 目的：机器人不在配置表里——它的名称、IP、系统名只有扫描之后才知道，
        ///      所以必须"先发现、再让操作员选、最后连接"，不能像 PLC 那样从 Excel 读。
        /// 说明：原实现在循环里执行 abbRobotCommunications.Add(this)，把同一个对象加了 N 次，
        ///      字段还被最后一次循环覆盖，结果是"每一条都显示最后一台机器人的信息"。
        ///      这里直接返回 SDK 的 ControllerInfo 数组，由调用方按需转成界面模型，
        ///      不再让通讯类兼当数据类。
        /// </summary>
        /// <returns>扫描到的控制器数组；失败或没扫到时为空数组</returns>
        private ControllerInfo[] ScanControllers()
        {
            var scanner = new NetworkScanner();

            try
            {
                // 作用：先发起扫描再取结果。
                // 目的：GetControllers 取的是上一次扫描的缓存结果，不先 Scan 拿到的是空集合。
                scanner.Scan();

                ControllerInfo[] controllers = scanner.GetControllers(NetworkScannerSearchCriterias.Virtual);

                foreach (ControllerInfo info in controllers)
                {
                    // 信息全部输出到日志：现场排查"为什么列表里少了一台"时，
                    // 需要知道扫描到底看见了什么（名称、IP、系统、版本、是否虚拟机）
                    logger.Info($"扫描到机器人：{info.Name} | IP：{info.IPAddress} | 系统：{info.SystemName} | 版本：{info.Version} | 虚拟：{info.IsVirtual}");
                }

                return controllers;
            }
            catch (Exception ex)
            {
                // 作用：把扫描异常收口成空数组。
                // 目的：没接控制器、网段不通、SDK 权限不足都会走到这里；
                //      返回空数组让界面显示"未扫描到机器人"，而不是抛异常把整个页面打挂。
                logger.Error(ex, "扫描 ABB 控制器失败");
                return Array.Empty<ControllerInfo>();
            }
        }
        /// <summary>
        /// 让当前选择的这个机器人对象生效 选择哪个机器人 就使用哪个机器人
        /// </summary>
        /// <param name="name">机器人名称</param>
        public void SeclcetRobot(string name) 
        {
            controller =  listcontroller.FirstOrDefault(o => o.Name == name);
            
        }


        //
        //
        /// <summary>
        /// 读取数据
        /// </summary>
        /// <param name="controller">目标对象</param>
        /// <param name="abbName">机器人名</param>
        /// <param name="programName">目标程序</param>
        /// <param name="dataName">数据名称</param>
        /// <returns></returns>
        public object ReadAbbDataNum(string abbName, string programName, string dataName)
        {

            try
            {
                if (this.controller.IsMaster == false) ErrorViewModel.Errornotice("ABB主机请求失败,机器人连接异常", true, 1);
                RapidData rd = controller.Rapid.GetRapidData(abbName, programName, dataName);
                var obj = rd.Value.ToString().Trim();
                logger.Info($"读取数据成功  机器人:{abbName}  程序:{programName}  数据名称:{dataName}  数据值:{obj}");
                return obj;
            }
            catch (Exception ex)
            {
                //TODO: 此处需要增加日志
                logger.Error(ex, $"读取数据失败");
                //ErrorBox.Show(ex.ToString(), true);
                return "未连接到机器人";
            }


        }
        /// <summary>
        /// 读取数组
        /// </summary>
        /// <param name="controller"></param>
        /// <param name="abbName"></param>
        /// <param name="programName"></param>
        /// <param name="dataName"></param>
        /// <param name="array"></param>
        /// <returns></returns>
        public ArrayData ReadAbbDataArray(string abbName, string programName, string dataName)
        {

            try
            {
                if (controller.IsMaster == false) ErrorViewModel.Errornotice("ABB主机请求失败,机器人连接异常", true, 1);
                RapidData rd = controller.Rapid.GetRapidData(abbName, programName, dataName);
                if (rd != null)
                {
                    var array = (ArrayData)rd.Value;
                    logger.Info($"读取数组成功  机器人:{abbName}  程序:{programName}  数据名称:{dataName}  数组值:{array.ToString()}");
                    return array;
                }
                return null;
            }
            catch (Exception ex)
            {
                //TODO: 此处需要增加日志
                logger.Error(ex, $"读取数组失败");
                //MessageBox.Show(ex.ToString());
                return null;
            }


        }
        /// <summary>
        /// 获取当前选择的机器人坐标
        /// </summary>
        /// <param name="controller">目标对象</param>
        /// <param name="abbName">机器人名</param>
        /// <param name="programName">程序名</param>
        /// <param name="dataName">数据名</param>
        /// <returns></returns>
        public AbbRobotCommunication GetAbbXYZ(string abbName, string programName, string dataName)
        {

            if (controller.IsMaster == false && controller.OperatingMode == ControllerOperatingMode.Auto)
            {
                try
                {
                    using (var m = Mastership.Request(controller))
                    {
                        if (controller.IsMaster == false) ErrorViewModel.Errornotice("ABB主机请求失败,请先连接机器人再读取数据",true,1);
                        RapidData rd = controller.Rapid.GetRapidData(abbName, programName, dataName);
                        RobTarget rb = (RobTarget)rd.Value;
                        this.X = rb.Trans.X;
                        this.Y = rb.Trans.Y;
                        this.Z = rb.Trans.Z;
                        //logger.Info()
                    }
                }
                catch (Exception ex)
                {
                    //TODO: 此处需要增加日志
                    logger.Error(ex, $"读取坐标失败");
                    //MessageBox.Show(ex.ToString());
                }
            }
            return this;
        }


        /// <summary>
        /// 读取Bool量
        /// </summary>
        /// <param name="str">地址</param>
        /// <returns></returns>
        public Signal ReadAbbBool(string str)
        {
            try
            {

                Signal dopick = controller.IOSystem.GetSignal(str);
                if (dopick != null)
                {
                    logger.Info($"读取Bool量成功  地址:{str}  数据值:{dopick.ToString()}");
                    return dopick;
                }
                logger.Error($"读取Bool量失败  地址:{str} ");
                return dopick;

            }
            catch (Exception ex)
            {

                logger.Error("读取时发生异常" + ex, $"读取Bool量失败  地址:{str} ");
                return null;
            }
        }
        /// <summary>
        /// 写入Bool量
        /// </summary>
        /// <param name="str">地址</param>
        /// <param name="str1"></param>
        public void WriteAbbBools(string address, string value)
        {
            try
            {
                Signal signal = controller.IOSystem.GetSignal(address);
                DigitalSignal sig = (DigitalSignal)signal;
                if (value == "1")
                {
                    sig.Set();
                }
                else
                {
                    sig.Reset();
                }
                Signal signal2 = controller.IOSystem.GetSignal(address);
                GroupSignal group = (GroupSignal)signal2;
                group.Value = Convert.ToSingle(value);
                logger.Info($"写入Bool量成功  地址:{address}  数据值:{value}");
            }
            catch (Exception ex)
            {
                //TODO: 此处需要增加日志
                logger.Error(ex, $"写入Bool量失败  地址:{address}  数据值:{value}");
                //MessageBox.Show(ex.ToString());
            }
        }

        /// <summary>
        /// 写入Num数据
        /// </summary>
        /// <param name="controller">目标对象</param>
        /// <param name="str">写入的值</param>
        public void WriteAbbNum(string robotName, string programName, string dataName, string str)
        {
            try
            {   //获取写入Rapid权限
                using (Mastership.Request(controller.Rapid))
                {
                    RapidData Rd = controller.Rapid.GetRapidData(robotName, programName, dataName);
                    Num num = (Num)Rd.Value;
                    num.FillFromString2(str);
                    Rd.Value = num;
                    logger.Info(($"数据{str}写入成功  机器人:{robotName}  程序:{programName}  数据名称:{dataName}  数据值:{str}"));
                    //MessageBox.Show($"数据{num}写入成功");
                }
                ;
            }
            catch (Exception ex)
            {
                //TODO: 此处需要增加日志
                logger.Error(ex, $"数据{str}写入失败  机器人:{robotName}  程序:{programName}  数据名称:{dataName}  数据值:{str}");
                //MessageBox.Show(ex.ToString());
            }
        }
        /// <summary>
        /// 像数组写入   2025.9.2 LSY
        /// </summary>
        /// <param name"robotName">机器人名称</param>
        /// <param name="programName">程序名称 指明你要向机器人的哪段程序的变量写入 因为ABB机器人的每个子程序都可以单独设置自己的局部变量</param>
        /// <param name="dataName">数据名称 </param>
        /// <param name="str"> 写入的值</param>
        public void WriteAbbArray(string robotName, string programName, string dataName, string str)
        {
            try
            {
                using (Mastership.Request(controller.Rapid))
                {
                    RapidData Rd = controller.Rapid.GetRapidData(robotName, programName, dataName);
                    if (Rd.IsArray)
                    {
                        ArrayData array = (ArrayData)Rd.Value;
                        array.FillFromString(str);
                        logger.Info(($"数组数据{str}写入成功  机器人:{robotName}  程序:{programName}  数据名称:{dataName}  数据值:{str}"));
                    }
                    
                    //MessageBox.Show("数值已修改");
                }
                ;
            }
            catch (Exception ex)
            {
                //TODO: 此处需要增加日志
                logger.Error(ex, $"数组数据{str}写入失败  机器人:{robotName}  程序:{programName}  数据名称:{dataName}  数据值:{str}");
                //MessageBox.Show(ex.ToString());
            }
        }
        /// <summary>
        /// 向数组中的某一个写入
        /// </summary>
        /// <param name="robotName">机器人名称</param>
        /// <param name="programName">程序名称</param>
        /// <param name="dataName">数据名</param>
        /// <param name="str">写入的数据</param>
        /// <param name="number">下标</param>
        public void WriteAbbArray(string robotName, string programName, string dataName, string str, int number)
        {
            try
            {
                using (Mastership.Request(controller.Rapid))
                {
                    RapidData Rd = controller.Rapid.GetRapidData();
                    if (Rd.IsArray)
                    {
                        Num num = (Num)Rd.ReadItem(number);
                        num.Value = Convert.ToInt32(str);
                        logger.Info(($"数组数据{str}写入成功  机器人:{robotName}  程序:{programName}  数据名称:{dataName}  数据值:{str}"));
                    }
                    //MessageBox.Show("数值已修改");
                }
                ;
            }
            catch (Exception ex)
            {
                //TODO: 此处需要增加日志
                logger.Error(ex, $"数组数据{str}写入失败  机器人:{robotName}  程序:{programName}  数据名称:{dataName}  数据值:{str}");
                //MessageBox.Show(ex.ToString());
            }
        }
        /// <summary>
        /// 获取当前世界坐标数据
        /// </summary>
        public void GetRobotRealWorldTimeGestures()
        {
            RobTarget robTarget = controller.MotionSystem.ActiveMechanicalUnit.GetPosition(CoordinateSystemType.World);

            this.X = robTarget.Trans.X;
            this.Y = robTarget.Trans.Y;
            this.Z = robTarget.Trans.Z;
            robTarget.Rot.ToEulerAngles(out this.X, out this.Y, out this.Z);

        }
        /// <summary>
        /// 获取工具坐标系
        /// </summary>
        private void GetRobotToolRealTimeGestures()
        {
            RobTarget robTarget = controller.MotionSystem.ActiveMechanicalUnit.GetPosition(CoordinateSystemType.World);
            this.X = robTarget.Trans.X;
            this.Y = robTarget.Trans.Y;
            this.Z = robTarget.Trans.Z;
            robTarget.Rot.ToEulerAngles(out this.X, out this.Y, out this.Z);

        }

        /// <summary>
        /// 获取已知所有数据
        /// </summary>
        /// <param name="RobotDataValue">机器人名称 数据名称 数据类型 数据所在程序名称  </param>
        public ObservableCollection<AbbRobotValueModel> GetAllAbbRobotDataValue(List<Tuple<string, string, string, string>> RobotDataValue)
        {
            //获取时使用
            var Abbcontroller = listcontroller.FirstOrDefault(o => o.Name == RobotDataValue[0].Item1);
            List< AbbRobotValueModel> AbbRobotValueModels = new List<AbbRobotValueModel> ();
            ObservableCollection<AbbRobotValueModel> abbRobotValueModels = new  ObservableCollection<AbbRobotValueModel>();
            try
            {
                if (Abbcontroller != null)
                {
                    if (Abbcontroller.IsMaster == false) ErrorViewModel.Errornotice("ABB主机请求失败,请先连接机器人再读取数据", true, 2);

                    foreach (var item in RobotDataValue)
                    {
                       
                            RapidData rd = Abbcontroller.Rapid.GetRapidData(item.Item1, item.Item4, item.Item2);
                            var obj = rd.Value.ToString().Trim();
                            AbbRobotValueModels.Add(new AbbRobotValueModel() { Name = item.Item1,Address = Abbcontroller.IPAddress.ToString(),Value = obj });
                            //ErrorViewModel.Errornotice("机器人名称不匹配,请检查", true, 1);
                            //return new ObservableCollection<AbbRobotValueModel>() { new AbbRobotValueModel() { Name = item.Item1, Value = "机器人名称不匹配,请检查", Address = Abbcontroller.IPAddress.ToString() } };

                    }
                    foreach (var item in AbbRobotValueModels)
                    {
                        abbRobotValueModels.Add(item);
                    }
                    return abbRobotValueModels; // ObservableCollection<AbbRobotValueModel>() { new AbbRobotValueModel() { Name = RobotDataValue.Item1, Value = obj, Address = Abbcontroller.IPAddress.ToString() } };
                }
                else
                {
                    logger.Error($"读取数据失败  机器人:{RobotDataValue[0].Item1}  程序:{RobotDataValue[0].Item4}  数据名称:{RobotDataValue[0].Item2}  数据值:未连接到机器人");
                    return abbRobotValueModels; //new ObservableCollection<AbbRobotValueModel>() { new AbbRobotValueModel() { Name = RobotDataValue.Item1, Value = "未连接到机器人", Address = Abbcontroller.IPAddress.ToString() } };

                }
            }
            catch (Exception ex)
            {
                //TODO: 此处需要增加日志
                logger.Error(ex, $"读取数据失败");
                return new ObservableCollection<AbbRobotValueModel>() { new AbbRobotValueModel() { Name = RobotDataValue[0].Item1, Value = "未连接到机器人", Address = Abbcontroller.IPAddress.ToString() } };
            }
        }

        /// <summary>
        /// 读取当前会话机器人上的点位值。
        /// 作用：按变量表第 3 张表的配置，逐条读 RAPID 数据；单条失败只标记该条，不影响其余点位。
        /// 目的：上面那个 GetAllAbbRobotDataValue 依赖 listcontroller，而 listcontroller 只有
        ///      ConnAllRobot 才会填充——自动全连已经取消，它如今永远走"未连接到机器人"分支。
        ///      这里改用当前会话 controller（ConnRobot 建立的那个），并补上空列表保护
        ///      （原方法直接取 RobotDataValue[0]，传入空表会抛索引越界）。
        /// </summary>
        /// <param name="points">每项为 (机器人名称, 数据名称, 数据类型, 所属程序)</param>
        /// <returns>点位当前值；未连接或没有配置时返回空列表</returns>
        public List<AbbRobotValueModel> ReadPoints(List<Tuple<string, string, string, string>> points)
        {
            var result = new List<AbbRobotValueModel>();

            if (points is null || points.Count == 0) return result;

            if (controller is null || !controller.Connected)
            {
                logger.Warn("机器人点位读取跳过：当前没有已连接的会话");
                return result;
            }

            foreach (var p in points)
            {
                try
                {
                    // 实参顺序沿用原实现 (机器人名, 程序名, 数据名)。
                    // 注意：如果现场出现"连接正常但读不到值"，优先核对这里在 SDK 里的参数顺序，
                    //      不同版本 PC SDK 的 GetRapidData 重载不一样。
                    RapidData rd = controller.Rapid.GetRapidData(p.Item1, p.Item4, p.Item2);

                    result.Add(new AbbRobotValueModel
                    {
                        Name = p.Item2,
                        Address = p.Item4,
                        Value = rd.Value?.ToString()?.Trim() ?? string.Empty
                    });
                }
                catch (Exception ex)
                {
                    // 单条读失败不中断整轮：某个变量名写错不该让其余点位全看不到
                    logger.Warn(ex, $"读取机器人点位「{p.Item2}」失败");

                    result.Add(new AbbRobotValueModel
                    {
                        Name = p.Item2,
                        Address = p.Item4,
                        Value = "读取失败"
                    });
                }
            }

            return result;
        }
    }
}
