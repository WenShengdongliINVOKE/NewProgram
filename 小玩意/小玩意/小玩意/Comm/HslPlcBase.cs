using HslCommunication;
using NLog;

namespace 小玩意.Comm
{
    /// <summary>
    /// 基于 HslCommunication 的 PLC 通讯基类，也是全项目唯一的 PLC 通讯契约。
    /// 作用：把「读点位、写点位、连接检查、异常兜底」这些各品牌完全一致的部分收敛到一处，
    ///      子类只负责创建驱动对象并转发七个核心读写方法。
    /// 目的：松下、汇川、欧姆龙、Modbus 四个驱动的调用方式几乎一样，
    ///      如果每个类各写一份 ReadPlc 和四个写入方法，就会出现四份几乎相同的代码，
    ///      以后修一个 bug 要改四处，漏一处就是一个只在实际某个品牌上暴露的问题。
    ///      原来这里还挂着一个 IPlccommiunctionCommand 接口，已删除：
    ///      那四个方法在整个项目里没有任何一处通过接口调用，上层持有的都是 List&lt;Siemens&gt; 这类具体类型，
    ///      留一个没人当接口用的接口只会让人误以为存在统一的多态入口。
    /// </summary>
    public abstract class HslPlcBase : IDisposable
    {
        private static readonly Logger logger = LogManager.GetCurrentClassLogger();

        /// <summary>
        /// 读取字符串时的固定长度。
        /// 作用：HslCommunication 读字符串必须指定长度。
        /// 目的：PLC 里的字符串点位多数是按固定长度分配的，30 与现有 SanLing 实现保持一致；
        ///      长度小于实际内容会被截断，大于分配长度则会读到相邻变量的数据。
        /// </summary>
        protected const ushort StringReadLength = 30;

        /// <summary>品牌名，用于日志定位是哪个驱动出的问题</summary>
        protected abstract string DriverName { get; }

        /// <summary>当前是否已连接</summary>
        public bool IsConnected { get; protected set; }

        /// <summary>建立连接</summary>
        public abstract bool Connect();

        #region 子类需要实现的核心读写

        protected abstract OperateResult<bool> ReadBoolCore(string address);
        protected abstract OperateResult<short> ReadInt16Core(string address);
        protected abstract OperateResult<int> ReadInt32Core(string address);
        protected abstract OperateResult<float> ReadFloatCore(string address);
        protected abstract OperateResult<string> ReadStringCore(string address, ushort length);
        protected abstract OperateResult WriteInt16Core(string address, short value);
        protected abstract OperateResult WriteInt32Core(string address, int value);
        protected abstract OperateResult WriteStringCore(string address, string value);

        /// <summary>释放底层驱动对象</summary>
        protected abstract void DisposeCore();

        #endregion

        /// <summary>
        /// 读取点位。
        /// 作用：按调用方传入的类型示例推断目标类型，转发到对应的强类型读取方法。
        /// 目的：调用方传进来的是一个类型示例值，而每个品牌驱动的读取方法是分开的（ReadBool / ReadInt16 ...），
        ///      这里做一次分派，子类就不必各自重复这段 switch。
        /// </summary>
        /// <typeparam name="T">由示例值推断的类型</typeparam>
        /// <param name="type">类型示例值，只用于推断，不参与解析</param>
        /// <param name="address">点位地址</param>
        /// <returns>读到的值；失败时返回 default(T)</returns>
        public T ReadPlc<T>(T type, string address)
        {
            if (!IsConnected)
            {
                logger.Warn($"{DriverName} 未连接，读取被忽略（地址 {address}）");
                return default(T)!;
            }

            object? boxed = type;

            try
            {
                if (boxed is bool)
                {
                    OperateResult<bool> result = ReadBoolCore(address);
                    return result.IsSuccess ? (T)(object)result.Content : ReadFailed<T>(address, result.Message);
                }

                if (boxed is short)
                {
                    OperateResult<short> result = ReadInt16Core(address);
                    return result.IsSuccess ? (T)(object)result.Content : ReadFailed<T>(address, result.Message);
                }

                if (boxed is int)
                {
                    OperateResult<int> result = ReadInt32Core(address);
                    return result.IsSuccess ? (T)(object)result.Content : ReadFailed<T>(address, result.Message);
                }

                if (boxed is float)
                {
                    OperateResult<float> result = ReadFloatCore(address);
                    return result.IsSuccess ? (T)(object)result.Content : ReadFailed<T>(address, result.Message);
                }

                if (boxed is string)
                {
                    OperateResult<string> result = ReadStringCore(address, StringReadLength);
                    return result.IsSuccess ? (T)(object)result.Content : ReadFailed<T>(address, result.Message);
                }

                logger.Warn($"{DriverName} 不支持的数据类型 {typeof(T).Name}（地址 {address}）");
                return default(T)!;
            }
            catch (Exception ex)
            {
                // 作用：把驱动抛出的异常收口成默认值。
                // 目的：单个点位读失败不该让整个轮询循环退出，
                //      否则一个地址写错就会导致整页数据都不刷新。
                logger.Error(ex, $"{DriverName} 读取异常（地址 {address}）");
                return default(T)!;
            }
        }

        /// <summary>读取失败时记一条警告并返回默认值</summary>
        private T ReadFailed<T>(string address, string message)
        {
            logger.Warn($"{DriverName} 读取失败（地址 {address}）：{message}");
            return default(T)!;
        }

        /// <summary>
        /// 写入 32 位整数。
        /// 作用：先把文本解析成 int，再交给驱动写入。
        /// 目的：本方法接收的是字符串，不解析就直接给驱动会抛类型转换异常，
        ///      事先 TryParse 能返回 false 并留下可读的日志。
        /// </summary>
        public bool WritePlcInt32(string DBaddress, string value)
        {
            if (!int.TryParse(value, out int parsed))
            {
                logger.Warn($"{DriverName} 写入 Int32 失败：\"{value}\" 不是合法整数（地址 {DBaddress}）");
                return false;
            }

            return ExecuteWrite(DBaddress, () => WriteInt32Core(DBaddress, parsed));
        }

        /// <summary>写入 16 位整数</summary>
        public bool WritePlcInt16(string DBaddress, string value)
        {
            if (!short.TryParse(value, out short parsed))
            {
                logger.Warn($"{DriverName} 写入 Int16 失败：\"{value}\" 不是合法 16 位整数（地址 {DBaddress}）");
                return false;
            }

            return ExecuteWrite(DBaddress, () => WriteInt16Core(DBaddress, parsed));
        }

        /// <summary>写入字符串（原样发送）</summary>
        public bool WritePlcByte(string DBaddress, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                logger.Warn($"{DriverName} 写入内容为空，已忽略（地址 {DBaddress}）");
                return false;
            }

            return ExecuteWrite(DBaddress, () => WriteStringCore(DBaddress, value));
        }

        /// <summary>
        /// 统一执行写入。
        /// 作用：检查连接、调用驱动、把 OperateResult 翻译成 bool 并记日志。
        /// 目的：HslCommunication 的写操作不抛异常，失败信息全在返回值里；
        ///      不逐处判断就会"点了写入界面没反应，也不知道到底写没写进去"。
        /// </summary>
        /// <param name="address">点位地址，用于日志</param>
        /// <param name="call">实际的驱动写入调用</param>
        private bool ExecuteWrite(string address, Func<OperateResult> call)
        {
            if (!IsConnected)
            {
                logger.Warn($"{DriverName} 未连接，写入被丢弃（地址 {address}）");
                return false;
            }

            try
            {
                OperateResult result = call();
                if (!result.IsSuccess)
                {
                    logger.Warn($"{DriverName} 写入失败（地址 {address}）：{result.Message}");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"{DriverName} 写入异常（地址 {address}）");
                return false;
            }
        }

        /// <summary>释放资源</summary>
        public void Dispose()
        {
            IsConnected = false;
            DisposeCore();
            logger.Info($"{DriverName} 通讯对象已释放");
        }
    }
}
