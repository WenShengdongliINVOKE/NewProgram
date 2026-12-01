using HslCommunication;
using HslCommunication.Profinet.Omron;

namespace 小玩意.Comm
{
    /// <summary>
    /// 欧姆龙 PLC 通讯。
    /// 作用：基于 HslCommunication 的 OmronFinsNet 实现点位读写。
    /// 目的：欧姆龙走 FINS 协议，除了 IP 和端口，还需要网络号与节点号才能寻址，
    ///      这是它与其他品牌最大的差别，所以这两个参数必须由配置传入。
    /// </summary>
    internal sealed class OmronComm : HslPlcBase
    {
        private readonly OmronFinsNet _plc;

        /// <summary>
        /// 初始化欧姆龙通讯对象。
        /// 作用：创建 FINS 驱动对象。
        /// 目的：FINS 地址是「网络号 + 节点号 + 单元号」三段结构，理论上要指定目标网络与节点；
        ///      但当前引用的 HslCommunication 12.5.1 没有对外暴露这两项的 setter，
        ///      驱动会按 IP 自动推导节点号（取 IP 最后一段），单机直连场景可直接使用。
        ///      networkNo / nodeNo 保留在签名里，等驱动升级或改为自行拼报文时再启用，
        ///      这样调用方不必跟着改构造参数。
        /// </summary>
        /// <param name="ip">PLC 的 IP 地址</param>
        /// <param name="port">FINS/TCP 端口，默认 9600</param>
        /// <param name="networkNo">目标网络号（当前版本未生效）</param>
        /// <param name="nodeNo">目标节点号（当前版本未生效，由驱动按 IP 推导）</param>
        public OmronComm(string ip, int port, byte networkNo = 0, byte nodeNo = 1)
        {
            _plc = new OmronFinsNet(ip, port);
            Address = ip;
        }

        protected override string DriverName => "欧姆龙";

        /// <summary>连接 PLC</summary>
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
