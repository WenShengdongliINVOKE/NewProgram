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
    ///      返回类型原来是一个独立的通讯接口 IPlccommiunctionCommand，该接口已删除，
    ///      改为直接返回 HslPlcBase——它本身就是全项目唯一的通讯契约，再套一层接口没有任何调用方受益。
    /// </summary>
    interface IPlcCommunicationModel
    {
        List<HslPlcBase> GetPlcModels();

    }
}
