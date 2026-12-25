using SPT_AKI_Profile_Editor.Core.ProfileClasses;
using System.Windows;
using System.Windows.Controls;

namespace SPT_AKI_Profile_Editor.Views.ExtendedControls
{
    /// <summary>
    /// Логика взаимодействия для Info.xaml
    /// </summary>
    public partial class Info : UserControl
    {
        public static readonly DependencyProperty CharacterProperty =
            DependencyProperty.Register(nameof(Character), typeof(Character), typeof(Info), new PropertyMetadata(null));

        public Info() => InitializeComponent();

        private void RestoreHealth_Click(object sender, RoutedEventArgs e)
        {
            if (Character?.Health?.BodyParts is not { } parts) return;
            foreach (var metric in new[] { parts.Head?.Health, parts.Chest?.Health, parts.Stomach?.Health,
                parts.LeftArm?.Health, parts.RightArm?.Health, parts.LeftLeg?.Health, parts.RightLeg?.Health,
                Character.Health.Energy, Character.Health.Hydration })
            {
                if (metric != null) metric.Current = metric.Maximum;
            }
        }

        public Character Character
        {
            get { return (Character)GetValue(CharacterProperty); }
            set { SetValue(CharacterProperty, value); }
        }
    }
}
