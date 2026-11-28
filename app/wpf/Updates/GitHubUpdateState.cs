using System;
using System.Threading.Tasks;
using System.Windows;

namespace CompInfo.Wpf
{
    // Standalone programs distributed as GitHub Release assets.
    internal sealed class GitHubUpdateState : UpdateState
    {
        readonly string product, restartArguments;
        readonly GitHubExeUpdate source;
        GitHubExeUpdate.Release latest;
        public Func<string> BlockReason { get; set; }
        public override string InstallBlocked { get { return BlockReason?.Invoke(); } }

        public GitHubUpdateState(IniSettings settings, string product, string tag, string restartArguments = "")
            : base(settings)
        {
            this.product = product;
            this.restartArguments = restartArguments;
            source = new GitHubExeUpdate(product, tag, AppVersion.Text);
        }

        protected override void Cleanup() { Task.Run(() => source.CleanPrevious(Fmt.ExePath)); }

        protected override async Task<string> FindNewVersion()
        {
            latest = await Task.Run(() => source.Latest());
            return latest?.VersionText;
        }

        public override async void Install(Window owner)
        {
            if (Available == null || Checking || Installing || InstallBlocked != null) return;
            if (!Dialog.Ask(owner, L.F("Установить {0} {1} и перезапустить программу?", product, Available), L.T("Установить"))) return;
            // Modal confirmation pumps the dispatcher: a copy may have started in the meantime.
            if (InstallBlocked != null) { NotifyChanged(); return; }
            Installing = true;
            owner.IsEnabled = false;
            NotifyChanged();
            bool restarted = false;
            try
            {
                await Task.Run(() => source.DownloadAndRestart(latest, Fmt.ExePath, restartArguments));
                restarted = true;
            }
            catch (Exception e)
            {
                owner.IsEnabled = true;
                Dialog.Show(owner, L.T("Обновление не выполнено: ") + e.Message);
            }
            finally { Installing = false; owner.IsEnabled = true; NotifyChanged(); }
            if (restarted) Application.Current.Shutdown();
        }
    }
}
