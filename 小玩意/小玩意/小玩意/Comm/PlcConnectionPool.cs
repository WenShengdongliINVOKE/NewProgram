using System.Linq;

namespace 小玩意.Comm
{
    /// <summary>
    /// PLC 连接池。
    /// 作用：集中持有已建立的通讯对象，供各页面按地址查询。
    /// 目的：原先这些连接对象放在 ConnectDeviceViewModel 的一个 public static 字段里，
    ///      S7CommViewModel 直接读那个字段——两个视图模型靠一个可写的静态字段通信，
    ///      既没有明确的归属（谁负责创建、谁负责释放），也没法替换或测试，
    ///      更麻烦的是它让"必须先打开连接设备页"变成了隐式前提。
    ///      收成一个独立服务后，依赖关系变成构造参数，谁需要谁声明。
    /// 线程安全：自动连接是并行建连的，读写都加锁；对外只给快照，避免遍历时被并发修改。
    /// </summary>
    public sealed class PlcConnectionPool
    {
        /// <summary>
        /// 全局共享实例。
        /// 说明：连接是进程级资源（一个控制器只能有一条会话），用共享实例而不是每页一份，
        ///      是为了让"连接设备页连上的设备"和"PLC 信息页看到的设备"是同一批对象。
        /// </summary>
        public static PlcConnectionPool Shared { get; } = new();

        private readonly List<IPlccommiunctionCommand> _connections = new();

        /// <summary>保护 _connections 的锁：自动连接会用 Parallel 并发写入</summary>
        private readonly object _gate = new();

        /// <summary>
        /// 取当前所有连接的快照。
        /// 作用：返回一份独立数组，调用方遍历时不会被并发写入影响。
        /// 目的：直接暴露内部 List 会在遍历中抛"集合已被修改"，
        ///      而这类异常发生在后台线程，表现为"状态点偶尔不刷新"，极难复现。
        /// </summary>
        public IPlccommiunctionCommand[] Snapshot()
        {
            lock (_gate)
            {
                return _connections.ToArray();
            }
        }

        /// <summary>
        /// 按地址查找连接对象。
        /// 作用：设备行点击后，用它的 IP 找到对应的通讯实例。
        /// 目的：同一个地址可能因为重连而存在多个旧实例，这里取最后一个加入的（最新的那个）。
        /// </summary>
        /// <param name="address">设备 IP 或串口标识</param>
        /// <returns>找到的连接；没有时返回 null</returns>
        public IPlccommiunctionCommand? FindByAddress(string? address)
        {
            if (string.IsNullOrWhiteSpace(address)) return null;

            lock (_gate)
            {
                return _connections.LastOrDefault(c => c.Address == address);
            }
        }

        /// <summary>
        /// 用新连接替换同一地址的旧连接。
        /// 作用：先移除同地址的旧实例，再放入新的。
        /// 目的：反复连接同一台设备时，不移除旧实例会让池里堆出多条连接——
        ///      读取时不知道该用哪一条，而且旧会话会一直占着控制器的连接数。
        /// </summary>
        public void Replace(string? address, IPlccommiunctionCommand connection)
        {
            lock (_gate)
            {
                if (!string.IsNullOrWhiteSpace(address))
                {
                    _connections.RemoveAll(c => c.Address == address);
                }

                _connections.Add(connection);
            }
        }

        /// <summary>当前处于已连接状态的设备台数</summary>
        public int ConnectedCount()
        {
            lock (_gate)
            {
                return _connections.Count(c => c.IsConnected);
            }
        }
    }
}
