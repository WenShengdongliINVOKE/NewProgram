using CommunityToolkit.Mvvm.ComponentModel;
using 小玩意.Comm;

namespace 小玩意.Model
{
    /// <summary>
    /// 采集页面表格中的一行。
    /// 作用：把点位定义与它当前的读数绑在一起，供 DataGrid 直接显示。
    /// 目的：配置里有"这个点位是什么"，运行时才有"它现在是多少"；
    ///      两者分开存的话，界面每次刷新都要做一次关联查找，
    ///      而且超限判断也没地方落脚。
    ///      合成一行之后，值一变就就地判断并通知界面刷新颜色。
    /// </summary>
    public class AcquisitionRow : ObservableObject
    {
        /// <summary>工艺段，如 上料段 / 加工段 / 下料段</summary>
        public string Section { get; init; } = string.Empty;

        /// <summary>所属 PLC 名称</summary>
        public string DeviceName { get; init; } = string.Empty;

        /// <summary>PLC 的 IP，读取时用它去连接池里找通讯对象</summary>
        public string DeviceIp { get; init; } = string.Empty;

        /// <summary>数据点地址</summary>
        public string Address { get; init; } = string.Empty;

        /// <summary>数据点名称</summary>
        public string VariableName { get; init; } = string.Empty;

        /// <summary>数据类型，决定按哪种方式解析</summary>
        public PlcDataType DataType { get; init; }

        /// <summary>值上限，为空表示不判断</summary>
        public float? Max { get; init; }

        /// <summary>值下限，为空表示不判断</summary>
        public float? Min { get; init; }

        /// <summary>上限的显示文字，未配置时显示短横线而不是 0</summary>
        public string MaxText => Max.HasValue ? Max.Value.ToString("0.###") : "—";

        /// <summary>下限的显示文字，未配置时显示短横线</summary>
        public string MinText => Min.HasValue ? Min.Value.ToString("0.###") : "—";

        private string _value = "—";

        /// <summary>
        /// 当前读数。
        /// 作用：界面第五列显示的内容。
        /// 目的：未连接时显示"未连接"、读取失败时显示"读取失败"，
        ///      这些都不是数值，所以用字符串而不是 double 承载，
        ///      避免为了显示状态而塞一个假数字。
        /// </summary>
        public string Value
        {
            get => _value;
            set => SetProperty(ref _value, value);
        }

        private bool _isOutOfRange;

        /// <summary>
        /// 当前读数是否越界。
        /// 作用：为真时界面把该行数值标红。
        /// 目的：采集页面同时盯几十个点位，光看数字很难发现哪个超了；
        ///      标红能把注意力直接引到异常点上。
        /// </summary>
        public bool IsOutOfRange
        {
            get => _isOutOfRange;
            set => SetProperty(ref _isOutOfRange, value);
        }

        /// <summary>
        /// 按上下限判断读数是否越界。
        /// 作用：解析成功且超出区间时返回 true，其余情况一律 false。
        /// 目的：布尔量、字符串这类点位没有工艺范围，值也解析不成数字，
        ///      它们不该被标红；上下限留空的点位同理。
        /// </summary>
        /// <param name="rawValue">通讯层返回的原始文本</param>
        public bool CheckOutOfRange(string? rawValue)
        {
            if (!Max.HasValue && !Min.HasValue) return false;
            if (!float.TryParse(rawValue, out float numeric)) return false;

            if (Max.HasValue && numeric > Max.Value) return true;
            if (Min.HasValue && numeric < Min.Value) return true;

            return false;
        }
    }
}
