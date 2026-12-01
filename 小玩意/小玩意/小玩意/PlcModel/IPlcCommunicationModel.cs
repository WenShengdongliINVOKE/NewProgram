using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using 小玩意.Comm;

namespace 小玩意.PlcModel
{
    /// <summary>
    /// PLC 品牌模型接口。
    /// 作用：每个品牌类实现它，产出该品牌对应的通讯对象。
    /// 目的：界面导航栏靠反射扫描这个接口来发现品牌（见 PlcBrandCatalog），
    ///      新增一个品牌类就自动多一项导航，不需要改 XAML。
    ///      返回类型是通讯契约 IPlccommiunctionCommand——上层拿到后可以放进同一个集合，
    ///      用 LINQ 按地址筛选、按连接状态过滤，再调同一套读写方法，不必区分品牌。
    /// </summary>
    interface IPlcCommunicationModel
    {
        List<IPlccommiunctionCommand> GetPlcModels();

    }
}
