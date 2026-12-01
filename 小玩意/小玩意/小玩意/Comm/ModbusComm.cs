using HslCommunication;
using HslCommunication.ModBus;
using System.IO.Ports;

namespace 小玩意.Comm
{
    /// <summary>
    /// Modbus RTU 串口通讯。
    /// 作用：基于 HslCommunication 的 ModbusRtu 实现串口 Modbus 的点位读写。
    /// 目的：原实现是手工拼装报文、自己算 CRC，再交给 SerialPort 收发，
    ///      既容易在字节序上出错，也和其它品牌的通讯类风格完全不同。
    ///      改用 Hsl 自带驱动后，报文与校验都由库负责，这边只剩参数配置。
    /// </summary>
    internal sealed class ModbusComm : HslPlcBase
    {
        private readonly ModbusRtu _rtu;

        /// <summary>
        /// 初始化 Modbus RTU 通讯对象。
        /// 作用：按传入的串口参数配置驱动，但不打开串口。
        /// 目的：串口是独占资源，打开时机应由调用方掌握；
        ///      在构造里直接打开会让"创建对象失败"和"端口被占用"混成一个错误。
        /// </summary>
        /// <param name="baudRate">波特率</param>
        /// <param name="portName">串口号，如 COM3</param>
        /// <param name="parity">校验位</param>
        /// <param name="stopBits">停止位</param>
        /// <param name="dataBits">数据位</param>
        /// <param name="readTimeout">读取超时，单位毫秒</param>
        /// <param name="station">从站地址，默认 1</param>
        public ModbusComm(int baudRate, string portName, Parity parity,
                          StopBits stopBits, int dataBits, int readTimeout, byte station = 1)
        {
            _rtu = new ModbusRtu();

            // 作用：把串口参数交给驱动自己的串口配置回调。
            // 目的：Hsl 内部持有 SerialPort 实例，必须在打开前通过这个回调设置，
            //      自己另建一个 SerialPort 的话驱动读不到数据。
            _rtu.SerialPortInni(sp =>
            {
                sp.PortName = portName;
                sp.BaudRate = baudRate;
                sp.DataBits = dataBits;
                sp.Parity = parity;
                sp.StopBits = stopBits;

                // 超时设在串口上：ModbusRtu 本身没有超时属性，读等待由 SerialPort 控制。
                // 不能设 0，否则设备稍慢就立刻返回失败，表现为"偶尔能读到、多数时候全空"。
                if (readTimeout > 0) sp.ReadTimeout = readTimeout;
            });

            _rtu.Station = station;
        }

        protected override string DriverName => "Modbus RTU";

        /// <summary>打开串口</summary>
        public override bool Connect()
        {
            OperateResult result = _rtu.Open();
            IsConnected = result.IsSuccess;
            return IsConnected;
        }

        protected override OperateResult<bool> ReadBoolCore(string address) => _rtu.ReadBool(address);

        protected override OperateResult<short> ReadInt16Core(string address) => _rtu.ReadInt16(address);

        protected override OperateResult<int> ReadInt32Core(string address) => _rtu.ReadInt32(address);

        protected override OperateResult<float> ReadFloatCore(string address) => _rtu.ReadFloat(address);

        protected override OperateResult<string> ReadStringCore(string address, ushort length)
            => _rtu.ReadString(address, length);

        protected override OperateResult WriteInt16Core(string address, short value) => _rtu.Write(address, value);

        protected override OperateResult WriteInt32Core(string address, int value) => _rtu.Write(address, value);

        protected override OperateResult WriteStringCore(string address, string value) => _rtu.Write(address, value);

        /// <summary>
        /// 关闭串口并释放驱动。
        /// 作用：显式关闭串口句柄。
        /// 目的：串口不关闭会一直占用，别的程序（或本程序重连）都打不开，
        ///      必须先 Close 再 Dispose。
        /// </summary>
        protected override void DisposeCore()
        {
            _rtu.Close();
            _rtu.Dispose();
        }
    }
}
