using MahApps.Metro.IconPacks;
using System.Windows.Controls;

namespace SPT_AKI_Profile_Editor.Views
{
    public class WorkbenchPage : TabItem
    {
        public string Section { get; set; }
        public PackIconFontAwesomeKind Glyph { get; set; }
        public bool ShowSave { get; set; } = true;
        public bool GlobalScope { get; set; }
        public bool AllowEmptyProfile { get; set; }
    }
}
