using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace YukkuriMovieMaker4Hub
{
    public partial class BulkDownloadWindow : Window
    {
        public List<PluginCatalogItem> TargetPlugins { get; set; }
        public List<InstanceInfo> Instances { get; set; }
        public List<InstanceInfo> SelectedInstances => Instances.Where(i => i.IsSelected).ToList();
        public List<PluginCatalogItem> SelectedPlugins => TargetPlugins.Where(p => p.IsSelected).ToList();

        public BulkDownloadWindow(List<PluginCatalogItem> targetPlugins, List<InstanceInfo> instances, string? selectedInstanceId = null)
        {
            InitializeComponent();
            ThemeHelper.Sync(this);

            TargetPlugins = targetPlugins;
            foreach (var p in TargetPlugins)
            {
                p.IsSelected = true;
            }

            Instances = instances.Select(i => new InstanceInfo
            {
                Id = i.Id,
                Name = i.Name,
                ExePath = i.ExePath,
                IsSelected = string.IsNullOrEmpty(selectedInstanceId) || i.Id == selectedInstanceId
            }).ToList();

            this.DataContext = this;
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (!SelectedPlugins.Any())
            {
                ThemedMessageBox.Show(Translate.BulkDownloadInstance);
                return;
            }
            if (!SelectedInstances.Any())
            {
                ThemedMessageBox.Show(Translate.BulkDownloadSelectInstance);
                return;
            }
            this.DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            this.DialogResult = false;
        }
    }
}