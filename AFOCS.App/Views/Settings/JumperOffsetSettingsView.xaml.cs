using System.Windows.Controls;

namespace AFOCS.App.Views.Settings
{
    public partial class JumperOffsetSettingsView : UserControl
    {
        public JumperOffsetSettingsView()
        {
            InitializeComponent();
        }
    }

    public class JumperOffsetLeftSettingsView : JumperOffsetSettingsView;
    public class JumperOffsetRightSettingsView : JumperOffsetSettingsView;
}
