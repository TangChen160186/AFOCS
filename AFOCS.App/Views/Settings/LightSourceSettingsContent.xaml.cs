using System.Windows.Controls;

namespace AFOCS.App.Views.Settings
{
    /// <summary>
    /// 光源设置界面的公共内容（5V / 24V 共用）。
    /// 两个设置页各自有自己的同名视图 —— Caliburn 只按类名匹配视图（不会沿基类查找），
    /// 所以这里做成内容控件，由两个视图分别承载。
    /// </summary>
    public partial class LightSourceSettingsContent : UserControl
    {
        public LightSourceSettingsContent()
        {
            InitializeComponent();
        }
    }
}
