namespace 小玩意.Comm
{
    /// <summary>
    /// PLC 点位数据类型，全品牌通用。
    /// 作用：把配置表「数据类型」一列的文本映射成枚举，读取时据此选择强类型方法。
    /// 目的：西门子、三菱、松下、汇川、欧姆龙这几种 PLC 的点位类型本质上只有这五种，
    ///      原来 Siemens 和 SanLing 各自定义了一份内容完全相同的嵌套枚举
    ///      （都是 Bool=0 / Int16=1 / Int32=2 / String=3 / Real=4），
    ///      导致 GetAllPlcDataAddress 这类通用方法被绑死在某一个品牌上，没法跨品牌复用。
    ///      提取到通讯层之后，一个方法就能服务所有品牌。
    /// 注意：数值是配置解析的落库口径，不要随意调整已有项的值。
    /// </summary>
    public enum PlcDataType
    {
        /// <summary>布尔量，读线圈或 DBX 位</summary>
        Bool = 0,

        /// <summary>16 位有符号整数</summary>
        Int16 = 1,

        /// <summary>32 位有符号整数</summary>
        Int32 = 2,

        /// <summary>字符串，长度由读取方的固定长度决定</summary>
        String = 3,

        /// <summary>32 位浮点数</summary>
        Real = 4
    }
}
