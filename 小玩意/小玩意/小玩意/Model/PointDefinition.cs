using 小玩意.Comm;

namespace 小玩意.Model
{
    /// <summary>
    /// 一个采集点位的完整定义。
    /// 作用：把变量表里的一行配置整理成"属于哪个工艺段、哪台设备、什么地址、正常范围是多少"。
    /// 目的：PLC 详情面板只需要变量名/类型/地址就能读数，但采集页面还要按工艺段分组、
    ///      并判断数值是否越界。这些信息在变量表里是并列的几列，分散传递容易漏，
    ///      收成一个对象后，页面拿到的就是一份可直接绑定的完整数据。
    /// 说明：上限与下限允许为空——不是所有点位都有明确的工艺范围
    ///      （例如启动信号这类开关量），留空表示不做越界判断，
    ///      而不是当成 0 去比较。
    /// </summary>
    public sealed class PointDefinition
    {
        /// <summary>所属设备名称，对应设备表第一列</summary>
        public string DeviceName { get; init; } = string.Empty;

        /// <summary>变量名称，作为界面显示名</summary>
        public string VariableName { get; init; } = string.Empty;

        /// <summary>PLC 地址，如 DB1.0.0 / D100 / CIO100.0</summary>
        public string Address { get; init; } = string.Empty;

        /// <summary>数据类型，决定按哪种方式解析寄存器</summary>
        public PlcDataType DataType { get; init; }

        /// <summary>工艺段，用于在采集页面按工序把点位归堆</summary>
        public string Section { get; init; } = string.Empty;

        /// <summary>值上限，超过即视为越界；为空表示不判断</summary>
        public float? Max { get; init; }

        /// <summary>值下限，低于即视为越界；为空表示不判断</summary>
        public float? Min { get; init; }
    }
}
