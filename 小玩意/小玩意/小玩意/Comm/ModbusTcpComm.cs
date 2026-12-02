using HslCommunication;
using HslCommunication.ModBus;

namespace 小玩意.Comm
{
    /// <summary>
    /// 标准 Modbus TCP 通讯。
    /// 作用：基于 HslCommunication 的 ModbusTcpNet 实现点位读写。
    /// 目的：这个类原先叫 HechuanComm，按"禾川"这个品牌来命名。
    ///      但禾川并没有专用驱动，它走的完全是标准 Modbus TCP——
    ///      台达、第三方网关、电表，只要支持 Modbus TCP 都能用同一套代码。
    ///      按品牌命名会让人以为"换一家设备就得再写一个几乎一样的类"，
    ///      实际上只需要在配置表的「连接方式」里写 ModbusTCP 即可。
    /// 说明：站号（station）由配置决定；同一网段挂多台从站时，
    ///      站号不对会读到别的设备的数据，不能用默认值蒙。
    /// </summary>
    internal sealed class ModbusTcpComm : HslPlcBase
    {
        private readonly ModbusTcpNet _plc;

        /// <summary>
        /// 初始化 Modbus TCP 通讯对象。
        /// 作用：创建驱动并指定从站地址，但不发起连接。
        /// 目的：同一网段下可能挂多台从站，站号不对会读到别的设备的数据，
        ///      所以站号必须由配置提供，不能用默认值蒙。
        /// </summary>
        /// <param name="ip">PLC 的 IP 地址</param>
        /// <param name="port">端口号，默认 502</param>
        /// <param name="station">从站地址，默认 1</param>
        public ModbusTcpComm(string ip, int port, byte station = 1)
        {
            _plc = new ModbusTcpNet(ip, port, station);
            Address = ip;
        }

        protected override string DriverName => "Modbus TCP";

        /// <summary>连接设备</summary>
        public override bool Connect()
        {
            OperateResult result = _plc.ConnectServer();
            IsConnected = result.IsSuccess;
            return IsConnected;
        }

        protected override OperateResult<bool> ReadBoolCore(string address) => _plc.ReadBool(address);

        protected override OperateResult<short> ReadInt16Core(string address) => _plc.ReadInt16(address);

        protected override OperateResult<int> ReadInt32Core(string address) => _plc.ReadInt32(address);

        protected override OperateResult<float> ReadFloatCore(string address) => _plc.ReadFloat(address);

        protected override OperateResult<string> ReadStringCore(string address, ushort length)
            => _plc.ReadString(address, length);

        protected override OperateResult WriteInt16Core(string address, short value) => _plc.Write(address, value);

        protected override OperateResult WriteInt32Core(string address, int value) => _plc.Write(address, value);

        protected override OperateResult WriteStringCore(string address, string value) => _plc.Write(address, value);

        protected override void DisposeCore() => _plc.Dispose();
    }
}
