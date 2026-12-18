using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AllAppli.Models;
using AllAppli.Services;

namespace AllAppli;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<LauncherItem> games = [];
    private readonly ObservableCollection<LauncherItem> applications = [];
    private readonly ObservableCollection<HostedAppSession> runningApps = [];
    private readonly GlobalHotkeyService globalHotkey = new();
    private readonly DispatcherTimer clock = new();
    private readonly bool startedAutomatically;
    private readonly bool startedAsShell;
    private LauncherSettings settings = new();
    private bool settingsReady;
    private bool scanning;
    private bool introSkipped;
    private bool returningToWindows;
    private int artworkGeneration;

    public MainWindow(bool startedAutomatically, bool startedAsShell)
    {
        this.startedAutomatically = startedAutomatically;
        this.startedAsShell = startedAsShell;
        InitializeComponent();
        UpdateHero(null);
        UserNameText.Text = Environment.UserName;
        GameList.ItemsSource = games;
        AllGamesList.ItemsSource = games;
        AppsList.ItemsSource = applications;
        RunningAppsList.ItemsSource = runningApps;
        globalHotkey.RestoreRequested += (_, _) => _ = ReturnToWindowsAsync(confirm: false);
        SourceInitialized += (_, _) => globalHotkey.Attach(this);
        Closed += (_, _) => globalHotkey.Dispose();
        CollectionViewSource.GetDefaultView(games).Filter = item => Matches(item, SearchGames?.Text);
        CollectionViewSource.GetDefaultView(applications).Filter = item => Matches(item, SearchApps?.Text);
        clock.Interval = TimeSpan.FromSeconds(20);
        clock.Tick += (_, _) => UpdateClock();
        clock.Start();
        UpdateClock();
        Loaded += async (_, _) => await InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        settings = SettingsService.Load();
        try { ShellService.Synchronize(settings); }
        catch (Exception ex)
        {
            if (startedAsShell) settings.PcShellEnabled = true;
            StatusText.Text = "État du mode PC non vérifié : " + ex.Message;
        }
        ApplyTheme(settings.ThemeName);
        ApplyAccent(settings.AccentName);
        RefreshSettingControls();
        if (settings.StartFullscreen || settings.PcShellEnabled) EnterFullscreen();
        if (!settings.PcShellEnabled && settings.AutoStart && !StartupService.IsEnabled())
        {
            try { StartupService.SetEnabled(true); }
            catch (Exception ex) { StatusText.Text = "Démarrage automatique non configuré : " + ex.Message; }
        }
        var hour = DateTime.Now.Hour;
        GreetingText.Text = (hour < 12 ? "Bonjour" : hour < 18 ? "Bon après-midi" : "Bonsoir") + ", " + Environment.UserName;
        var introTask = PlayIntroAsync();
        await ScanAsync();
        await introTask;
        if (startedAsShell) StatusText.Text = "Mode PC complet actif. Ctrl+Maj+F12 rouvre le bureau Windows.";
        else if (startedAutomatically) StatusText.Text = "Ouvert automatiquement après ta connexion à Windows.";
    }

    private void RefreshSettingControls()
    {
        settingsReady = false;
        AutoStartCheck.IsChecked = settings.AutoStart;
        FullscreenCheck.IsChecked = settings.StartFullscreen;
        IntroCheck.IsChecked = settings.IntroEnabled;
        AutoStartCheck.IsEnabled = !settings.PcShellEnabled;
        FullscreenCheck.IsEnabled = !settings.PcShellEnabled;
        ShellModeBadge.Visibility = settings.PcShellEnabled ? Visibility.Visible : Visibility.Collapsed;
        ShellStatusText.Text = settings.PcShellEnabled
            ? startedAsShell
                ? "Mode PC complet actif : AllAppli est le shell de ta session Windows."
                : "Mode PC complet activé : AllAppli deviendra le shell à ta prochaine connexion."
            : "Mode PC complet désactivé : Windows conserve son bureau classique.";
        EnableShellButton.IsEnabled = !settings.PcShellEnabled;
        EnableShellButton.Content = settings.PcShellEnabled ? "Mode PC complet activé" : "Activer le mode PC complet";
        MinimizeButton.IsEnabled = !settings.PcShellEnabled;
        FullscreenButton.IsEnabled = !settings.PcShellEnabled;
        ExitButton.Content = settings.PcShellEnabled ? "Bureau Windows" : "Quitter";
        settingsReady = true;
    }

    private void EnableShell_Click(object sender, RoutedEventArgs e)
    {
        if (settings.PcShellEnabled) return;
        var answer = MessageBox.Show(this,
            "Activer AllAppli comme interface principale de ton PC ?\n\n" +
            "À ta prochaine connexion, AllAppli remplacera le bureau Windows pour ton compte uniquement. " +
            "Le mot de passe Windows reste nécessaire.\n\n" +
            "Tu pourras revenir au bureau depuis Réglages > Interface du PC ou avec Ctrl+Maj+F12. " +
            "L’ancienne configuration sera sauvegardée.",
            "Activer le mode PC complet", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            ShellService.Enable(settings);
            RefreshSettingControls();
            EnterFullscreen();
            StatusText.Text = "Mode PC complet activé. Il prendra la place du bureau à ta prochaine connexion.";
            MessageBox.Show(this,
                "Le mode PC complet est activé pour la prochaine connexion.\n\n" +
                "Garde AllAppli.exe dans son dossier actuel. Pour revenir en arrière : Réglages > Interface du PC > Revenir au bureau Windows, ou Ctrl+Maj+F12.",
                "Mode PC complet activé", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            RefreshSettingControls();
            MessageBox.Show(this, "Impossible d’activer le mode PC complet.\n\n" + ex.Message,
                "AllAppli", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void ReturnWindows_Click(object sender, RoutedEventArgs e) => await ReturnToWindowsAsync(confirm: true);

    private async Task ReturnToWindowsAsync(bool confirm)
    {
        if (returningToWindows) return;
        if (confirm && settings.PcShellEnabled)
        {
            var answer = MessageBox.Show(this,
                "Restaurer le bureau Windows et désactiver le mode PC complet ?\n\n" +
                "La configuration shell précédente et ton réglage de démarrage automatique seront restaurés.",
                "Revenir au bureau Windows", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
        }

        returningToWindows = true;
        try
        {
            if (settings.PcShellEnabled || ShellService.IsConfigured())
                ShellService.Restore(settings);
            DetachAllSessions();
            ShellService.StartWindowsExplorer();
            RefreshSettingControls();
            StatusText.Text = "Bureau Windows restauré. Fermeture d’AllAppli…";
            await Task.Delay(800);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            returningToWindows = false;
            MessageBox.Show(this,
                "Le bureau Windows n’a pas pu être restauré.\n\n" + ex.Message +
                "\n\nTu peux aussi utiliser Ctrl+Alt+Suppr > Gestionnaire des tâches > Exécuter une nouvelle tâche > explorer.exe.",
                "Retour au bureau", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task PlayIntroAsync()
    {
        if (!settings.IntroEnabled) return;
        IntroUserName.Text = Environment.UserName;
        IntroOverlay.Visibility = Visibility.Visible;
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        IntroCenter.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(520)) { EasingFunction = easing });
        IntroLogo.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420)) { EasingFunction = easing });
        if (IntroLogo.RenderTransform is ScaleTransform logoScale)
        {
            logoScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.78, 1, TimeSpan.FromMilliseconds(720)) { EasingFunction = easing });
            logoScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.78, 1, TimeSpan.FromMilliseconds(720)) { EasingFunction = easing });
        }
        if (IntroProgress.RenderTransform is ScaleTransform progressScale)
            progressScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(2200)) { EasingFunction = easing });
        await Task.Delay(2300);
        if (!introSkipped)
        {
            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(420)) { EasingFunction = easing };
            IntroCenter.BeginAnimation(OpacityProperty, fadeOut);
            await Task.Delay(430);
        }
        IntroOverlay.Visibility = Visibility.Collapsed;
    }

    private void SkipIntro_Click(object sender, RoutedEventArgs e)
    {
        introSkipped = true;
        IntroOverlay.Visibility = Visibility.Collapsed;
    }

    private async Task ScanAsync()
    {
        if (scanning) return;
        scanning = true;
        StatusText.Text = "Recherche de tes jeux et applications…";
        if (ScanGamesButton is not null) ScanGamesButton.IsEnabled = false;
        try
        {
            var currentSettings = settings;
            var result = await Task.Run(() =>
            {
                var gameResult = GameLibraryService.Scan(currentSettings);
                var appResult = ApplicationLibraryService.Scan(currentSettings);
                return (Games: gameResult, Apps: appResult);
            });
            ReplaceItems(games, result.Games.Items);
            ReplaceItems(applications, result.Apps.Items);
            ArtworkService.ApplyStoredArtwork(games, settings);
            foreach (var item in games.Concat(applications))
                item.IsFavorite = settings.FavoriteIds.Contains(item.Id);
            ApplyFavoriteOrder();
            GameCountText.Text = $"{games.Count:N0} jeu(x)";
            EmptyGamesText.Visibility = games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            GameList.SelectedIndex = games.Count > 0 ? 0 : -1;
            var notes = result.Games.Notes.Concat(result.Apps.Notes).ToList();
            StatusText.Text = $"{games.Count} jeu(x) et {applications.Count} application(s) détecté(s)." +
                (notes.Count > 0 ? " Certaines sources sont illisibles." : "");
            _ = LoadArtworkAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Le scan a échoué : " + ex.Message;
            MessageBox.Show(this, "Impossible de terminer le scan.\n\n" + ex.Message, "AllAppli", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            scanning = false;
            if (ScanGamesButton is not null) ScanGamesButton.IsEnabled = true;
        }
    }

    private async Task LoadArtworkAsync()
    {
        var generation = ++artworkGeneration;
        var snapshot = games.ToList();
        var progress = new Progress<string>(name =>
        {
            if (generation == artworkGeneration) StatusText.Text = "Recherche de la pochette de " + name + "…";
        });
        try
        {
            var count = await ArtworkService.DownloadMissingAsync(snapshot, settings, progress, CancellationToken.None);
            if (generation != artworkGeneration) return;
            ArtworkService.ApplyStoredArtwork(games, settings);
            GameList.Items.Refresh();
            AllGamesList.Items.Refresh();
            UpdateHero(SelectedGame());
            if (count > 0) StatusText.Text = $"{count} pochette(s) officielle(s) ajoutée(s) et mises en cache.";
            else StatusText.Text = "Bibliothèque affichée. Tu peux personnaliser chaque image depuis l’accueil.";
        }
        catch (Exception ex)
        {
            if (generation == artworkGeneration) StatusText.Text = "Certaines pochettes n’ont pas pu être téléchargées : " + ex.Message;
        }
    }

    private static void ReplaceItems(ObservableCollection<LauncherItem> target, IEnumerable<LauncherItem> source)
    {
        target.Clear();
        foreach (var item in source) target.Add(item);
    }

    private static bool Matches(object item, string? query) =>
        item is LauncherItem entry && (string.IsNullOrWhiteSpace(query) || entry.Name.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase));

    private LauncherItem? SelectedGame() => GamesView.Visibility == Visibility.Visible
        ? AllGamesList.SelectedItem as LauncherItem
        : GameList.SelectedItem as LauncherItem;

    private LauncherItem? CurrentItem() => WorkspaceView.Visibility == Visibility.Visible
        ? null
        : AppsView.Visibility == Visibility.Visible
            ? AppsList.SelectedItem as LauncherItem
            : SelectedGame();

    private void GameList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateHero(SelectedGame());

    private void UpdateHero(LauncherItem? item)
    {
        HeroName.Text = item?.Name ?? "Choisis ton prochain jeu";
        HeroSource.Text = item is null ? "TA BIBLIOTHÈQUE" : item.Source.ToUpperInvariant();
        HeroMeta.Text = item is null ? "Scanne ton PC ou ajoute un jeu manuellement." : item.InstallPath;
        HeroInitials.Text = item?.Initials ?? "A";
        HeroBackgroundImage.Source = item?.Artwork;
        HeroArtwork.Source = item?.Artwork;
        FavoriteButton.IsEnabled = item is not null;
        FavoriteButton.Content = item?.FavoriteLabel ?? "☆ Favori";
        ChooseArtworkButton.IsEnabled = item is not null;
        ResetArtworkButton.Visibility = item?.UsesCustomArtwork == true ? Visibility.Visible : Visibility.Collapsed;
        RemoveCustomButton.Visibility = item?.IsCustom == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGame() is not { } item) return;
        item.IsFavorite = !item.IsFavorite;
        if (item.IsFavorite) settings.FavoriteIds.Add(item.Id);
        else settings.FavoriteIds.Remove(item.Id);
        SettingsService.Save(settings);
        FavoriteButton.Content = item.FavoriteLabel;
        ApplyFavoriteOrder();
        CollectionViewSource.GetDefaultView(games).Refresh();
        StatusText.Text = item.IsFavorite ? item.Name + " ajouté aux favoris." : item.Name + " retiré des favoris.";
    }

    private void ChooseArtwork_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGame() is not { } item) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choisir une image pour " + item.Name,
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var stored = ArtworkService.SaveCustomArtwork(item, dialog.FileName);
            settings.CustomArtwork[item.Id] = stored;
            SettingsService.Save(settings);
            item.Artwork = IconService.FromArtwork(stored);
            item.UsesCustomArtwork = true;
            GameList.Items.Refresh();
            AllGamesList.Items.Refresh();
            UpdateHero(item);
            StatusText.Text = "Image de " + item.Name + " personnalisée.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Image non valide", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ResetArtwork_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGame() is not { } item) return;
        settings.CustomArtwork.Remove(item.Id);
        SettingsService.Save(settings);
        item.Artwork = null;
        item.UsesCustomArtwork = false;
        ArtworkService.ApplyStoredArtwork([item], settings);
        GameList.Items.Refresh();
        AllGamesList.Items.Refresh();
        UpdateHero(item);
        _ = LoadArtworkAsync();
    }

    private void ApplyFavoriteOrder()
    {
        var ordered = games.OrderBy(item => !item.IsFavorite).ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        ReplaceItems(games, ordered);
        var appOrdered = applications.OrderBy(item => !item.IsFavorite).ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        ReplaceItems(applications, appOrdered);
    }

    private void LaunchSelected_Click(object sender, RoutedEventArgs e) => Launch(CurrentItem());

    private void Item_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox list) Launch(list.SelectedItem as LauncherItem);
    }

    private async void Launch(LauncherItem? item)
    {
        if (item is null)
        {
            StatusText.Text = "Sélectionne d’abord un jeu ou une application.";
            return;
        }
        try
        {
            var process = LaunchService.Launch(item);
            StatusText.Text = "Lancement de " + item.Name + "…";
            if (!settings.PcShellEnabled) return;
            if (process is null)
            {
                StatusText.Text = item.Name + " a été ouvert, mais Windows ne permet pas de suivre son processus.";
                return;
            }
            await TrackProcessAsync(item, process);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Lancement impossible : " + ex.Message;
            MessageBox.Show(this, "Impossible de lancer " + item.Name + ".\n\n" + ex.Message,
                "AllAppli", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task TrackProcessAsync(LauncherItem item, System.Diagnostics.Process process)
    {
        var existing = runningApps.FirstOrDefault(session => session.Process.Id == process.Id);
        if (existing is not null)
        {
            ShowWorkspace(existing);
            return;
        }

        var session = new HostedAppSession { Item = item, Process = process };
        runningApps.Add(session);
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => Dispatcher.BeginInvoke(() => RemoveExitedSession(session));
        ShowWorkspace(session);

        try
        {
            session.WindowHandle = await WindowHostingService.WaitForMainWindowAsync(process, TimeSpan.FromSeconds(25));
            if (!runningApps.Contains(session) || process.HasExited) return;
            if (session.WindowHandle == IntPtr.Zero)
            {
                session.Status = "Aucune fenêtre intégrable détectée. L’application reste ouverte séparément.";
                RefreshWorkspace();
                return;
            }

            var host = new NativeAppHost();
            session.Host = host;
            AppHostGrid.Children.Add(host);
            session.Status = "Intégration de la fenêtre à AllAppli…";
            RefreshWorkspace();
            var ready = await Task.WhenAny(host.HandleReady, Task.Delay(5000));
            if (ready != host.HandleReady || !runningApps.Contains(session))
                throw new InvalidOperationException("La zone d’intégration n’a pas pu être créée.");

            WindowHostingService.Embed(session, host);
            session.Status = "Intégré à AllAppli. Utilise les onglets pour changer d’application.";
            StatusText.Text = item.Name + " est ouvert dans ton espace de travail.";
        }
        catch (Exception ex)
        {
            if (session.Host is not null) AppHostGrid.Children.Remove(session.Host);
            session.Host = null;
            session.IsEmbedded = false;
            session.Status = "Intégration impossible : " + ex.Message + " L’application reste disponible en fenêtre indépendante.";
            StatusText.Text = item.Name + " est ouvert en fenêtre indépendante.";
        }
        finally
        {
            if (runningApps.Contains(session)) RefreshWorkspace();
        }
    }

    private HostedAppSession? CurrentSession() => RunningAppsList.SelectedItem as HostedAppSession;

    private void ShowWorkspace(HostedAppSession session)
    {
        RunningAppsList.SelectedItem = session;
        ShowView("Workspace");
        RefreshWorkspace();
    }

    private void RunningApps_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshWorkspace();
        if (CurrentSession() is { IsEmbedded: true } session)
            Dispatcher.BeginInvoke(() => WindowHostingService.Focus(session));
    }

    private void RefreshWorkspace()
    {
        var current = CurrentSession();
        WorkspaceTitle.Text = current?.Name ?? "Espace de travail";
        WorkspaceModeText.Text = current?.Status ?? "Lance une application pour l’ouvrir dans AllAppli.";
        WorkspaceFallbackTitle.Text = current?.Name ?? "Aucune application en cours";
        WorkspaceFallbackText.Text = current is null
            ? "Lance un jeu ou une application : sa fenêtre s’ouvrira ici lorsqu’elle est compatible."
            : current.Status;
        WorkspaceFallback.Visibility = current?.IsEmbedded == true ? Visibility.Collapsed : Visibility.Visible;
        FocusExternalButton.IsEnabled = current is not null && current.WindowHandle != IntPtr.Zero;
        DetachAppButton.IsEnabled = current?.IsEmbedded == true;
        CloseAppButton.IsEnabled = current is not null;
        foreach (var session in runningApps)
        {
            if (session.Host is not null)
                session.Host.Visibility = ReferenceEquals(session, current) && session.IsEmbedded ? Visibility.Visible : Visibility.Collapsed;
        }
        RunningAppsList.Items.Refresh();
        NavWorkspace.Content = $"En cours ({runningApps.Count})";
        NavWorkspace.Visibility = runningApps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RemoveExitedSession(HostedAppSession session)
    {
        if (!runningApps.Contains(session)) return;
        if (session.Host is not null) AppHostGrid.Children.Remove(session.Host);
        var wasCurrent = ReferenceEquals(session, CurrentSession());
        runningApps.Remove(session);
        session.Process.Dispose();
        if (runningApps.Count > 0) RunningAppsList.SelectedIndex = 0;
        if (wasCurrent && runningApps.Count == 0) ShowView("Home");
        RefreshWorkspace();
    }

    private void DetachApp_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentSession() is not { IsEmbedded: true } session) return;
        try
        {
            WindowHostingService.Detach(session);
            if (session.Host is not null) AppHostGrid.Children.Remove(session.Host);
            session.Host = null;
            session.Status = "Application sortie d’AllAppli et disponible en fenêtre indépendante.";
            RefreshWorkspace();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Impossible de sortir cette fenêtre d’AllAppli.\n\n" + ex.Message,
                "Espace de travail", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void FocusExternal_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentSession() is { } session) WindowHostingService.Focus(session);
    }

    private async void CloseApp_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentSession() is not { } session) return;
        try
        {
            var closed = WindowHostingService.RequestClose(session);
            session.Status = closed ? "Fermeture de l’application…" : "L’application n’a pas accepté la demande de fermeture.";
            RefreshWorkspace();
            if (closed)
            {
                await Task.Delay(1500);
                if (runningApps.Contains(session) && !session.Process.HasExited)
                    StatusText.Text = session.Name + " est encore ouvert. Tu peux enregistrer ton travail puis réessayer.";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Impossible de fermer l’application.\n\n" + ex.Message,
                "Espace de travail", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void DetachAllSessions()
    {
        foreach (var session in runningApps.Where(session => session.IsEmbedded).ToList())
        {
            try { WindowHostingService.Detach(session); } catch { }
        }
    }

    private async void Scan_Click(object sender, RoutedEventArgs e) => await ScanAsync();

    private async void AddGame_Click(object sender, RoutedEventArgs e) => await AddCustomAsync(LauncherKind.Game);

    private async void AddApp_Click(object sender, RoutedEventArgs e) => await AddCustomAsync(LauncherKind.Application);

    private async Task AddCustomAsync(LauncherKind kind)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = kind == LauncherKind.Game ? "Ajouter un jeu" : "Ajouter une application",
            Filter = "Applications et raccourcis|*.exe;*.lnk|Tous les fichiers|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;
        var target = dialog.FileName;
        var arguments = "";
        var working = "";
        if (target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var shortcut = ApplicationLibraryService.ResolveShortcut(target);
            if (shortcut is null || !File.Exists(shortcut.Target))
            {
                MessageBox.Show(this, "Ce raccourci ne pointe pas vers une application accessible.", "AllAppli");
                return;
            }
            target = shortcut.Target;
            arguments = shortcut.Arguments;
            working = shortcut.WorkingDirectory;
        }
        if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(target))
        {
            MessageBox.Show(this, "Choisis un exécutable Windows ou un raccourci valide.", "AllAppli");
            return;
        }
        if (working.Length == 0) working = Path.GetDirectoryName(target) ?? "";
        var name = Path.GetFileNameWithoutExtension(target);
        if (settings.CustomEntries.Any(entry => entry.Kind == kind && entry.LaunchTarget.Equals(target, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText.Text = name + " est déjà dans tes ajouts.";
            return;
        }
        settings.CustomEntries.Add(new CustomLauncherEntry
        {
            Name = name,
            LaunchTarget = target,
            LaunchArguments = arguments,
            WorkingDirectory = working,
            Kind = kind
        });
        SettingsService.Save(settings);
        await ScanAsync();
        StatusText.Text = name + " a été ajouté.";
    }

    private async void RemoveCustom_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGame() is not { IsCustom: true } item) return;
        var answer = MessageBox.Show(this,
            "Retirer " + item.Name + " de la bibliothèque ? Aucun fichier du jeu ne sera supprimé.",
            "Retirer cet ajout", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        settings.CustomEntries.RemoveAll(entry => entry.Kind == item.Kind && entry.LaunchTarget.Equals(item.LaunchTarget, StringComparison.OrdinalIgnoreCase));
        settings.FavoriteIds.Remove(item.Id);
        SettingsService.Save(settings);
        await ScanAsync();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        CollectionViewSource.GetDefaultView(games).Refresh();
        CollectionViewSource.GetDefaultView(applications).Refresh();
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button) ShowView(button.Tag?.ToString() ?? "Home");
    }

    private void ShowView(string view)
    {
        HomeView.Visibility = view == "Home" ? Visibility.Visible : Visibility.Collapsed;
        GamesView.Visibility = view == "Games" ? Visibility.Visible : Visibility.Collapsed;
        AppsView.Visibility = view == "Apps" ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceView.Visibility = view == "Workspace" ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = view == "Settings" ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in new[] { NavHome, NavGames, NavApps, NavWorkspace, NavSettings })
        {
            var selected = button.Tag?.ToString() == view;
            button.Foreground = selected ? FindResource("TextBrush") as Brush : FindResource("MutedBrush") as Brush;
            button.Background = selected ? new SolidColorBrush(Color.FromRgb(37, 50, 70)) : Brushes.Transparent;
        }
        if (view == "Home") UpdateHero(SelectedGame());
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (!settingsReady) return;
        settings.AutoStart = !settings.PcShellEnabled && AutoStartCheck.IsChecked == true;
        settings.StartFullscreen = FullscreenCheck.IsChecked == true;
        settings.IntroEnabled = IntroCheck.IsChecked == true;
        try
        {
            if (!settings.PcShellEnabled) StartupService.SetEnabled(settings.AutoStart);
            SettingsService.Save(settings);
            StatusText.Text = "Réglages enregistrés.";
        }
        catch (Exception ex) { StatusText.Text = "Réglage non appliqué : " + ex.Message; }
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        settings.ThemeName = button.Tag?.ToString() ?? "Nebula";
        ApplyTheme(settings.ThemeName);
        if (settingsReady) SettingsService.Save(settings);
    }

    private void ApplyTheme(string? name)
    {
        var (glow, middle, canvas) = name switch
        {
            "Midnight" => (Color.FromRgb(44, 49, 82), Color.FromRgb(20, 23, 39), Color.FromRgb(9, 11, 18)),
            "Forest" => (Color.FromRgb(38, 66, 56), Color.FromRgb(18, 35, 31), Color.FromRgb(9, 18, 15)),
            "Ember" => (Color.FromRgb(74, 43, 41), Color.FromRgb(33, 23, 24), Color.FromRgb(16, 13, 14)),
            _ => (Color.FromRgb(36, 60, 76), Color.FromRgb(17, 27, 41), Color.FromRgb(8, 11, 18))
        };
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.85, 0.05),
            GradientOrigin = new Point(0.85, 0.05),
            RadiusX = 0.9,
            RadiusY = 0.9
        };
        brush.GradientStops.Add(new GradientStop(glow, 0));
        brush.GradientStops.Add(new GradientStop(middle, 0.42));
        brush.GradientStops.Add(new GradientStop(canvas, 1));
        AtmosphereGrid.Background = brush;
        Application.Current.Resources["CanvasBrush"] = new SolidColorBrush(canvas);
        IntroOverlay.Background = new SolidColorBrush(Color.FromArgb(242, canvas.R, canvas.G, canvas.B));
    }

    private void Accent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        settings.AccentName = button.Tag?.ToString() ?? "Teal";
        ApplyAccent(settings.AccentName);
        if (settingsReady) SettingsService.Save(settings);
    }

    private void ApplyAccent(string? name)
    {
        var color = name switch
        {
            "Amber" => Color.FromRgb(240, 198, 116),
            "Coral" => Color.FromRgb(240, 138, 155),
            _ => Color.FromRgb(98, 230, 212)
        };
        Application.Current.Resources["AccentBrush"] = new SolidColorBrush(color);
        Application.Current.Resources["AccentColor"] = color;
    }

    private void OpenData_Click(object sender, RoutedEventArgs e) => LaunchService.OpenFolder(SettingsService.DataFolder);

    private void Fullscreen_Click(object sender, RoutedEventArgs e)
    {
        if (settings.PcShellEnabled)
        {
            EnterFullscreen();
            return;
        }
        if (WindowState == WindowState.Maximized)
        {
            WindowState = WindowState.Normal;
            FullscreenButton.Content = "Plein écran";
        }
        else EnterFullscreen();
    }

    private void EnterFullscreen()
    {
        WindowState = WindowState.Maximized;
        FullscreenButton.Content = "Fenêtré";
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        if (!settings.PcShellEnabled) WindowState = WindowState.Minimized;
    }

    private async void Exit_Click(object sender, RoutedEventArgs e)
    {
        if (settings.PcShellEnabled) await ReturnToWindowsAsync(confirm: false);
        else Application.Current.Shutdown();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!settings.PcShellEnabled || returningToWindows || App.IsSessionEnding) return;
        e.Cancel = true;
        _ = ReturnToWindowsAsync(confirm: false);
    }

    private void Chrome_Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && WindowState != WindowState.Maximized) DragMove();
    }

    private async void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F12 && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            await ReturnToWindowsAsync(confirm: false);
            e.Handled = true;
            return;
        }
        if (IntroOverlay.Visibility == Visibility.Visible && e.Key is Key.Enter or Key.Escape or Key.Space)
        {
            SkipIntro_Click(sender, e);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Q && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (settings.PcShellEnabled) await ReturnToWindowsAsync(confirm: false);
            else Application.Current.Shutdown();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F11)
        {
            Fullscreen_Click(sender, e);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F5)
        {
            await ScanAsync();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            if (GamesView.Visibility == Visibility.Visible || AppsView.Visibility == Visibility.Visible || WorkspaceView.Visibility == Visibility.Visible || SettingsView.Visibility == Visibility.Visible)
                ShowView("Home");
            else if (WindowState == WindowState.Maximized) Fullscreen_Click(sender, e);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && Keyboard.FocusedElement is not TextBox && Keyboard.FocusedElement is not ButtonBase)
        {
            Launch(CurrentItem());
            e.Handled = true;
        }
    }

    private void HorizontalWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ListBox list) return;
        var viewer = FindVisualChild<ScrollViewer>(list);
        if (viewer is null) return;
        viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset - e.Delta * 0.8);
        e.Handled = true;
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) return match;
            var nested = FindVisualChild<T>(child);
            if (nested is not null) return nested;
        }
        return null;
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UserNameText.Visibility = ActualWidth < 1180 ? Visibility.Collapsed : Visibility.Visible;
        ClockText.Visibility = ActualWidth < 1030 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateClock()
    {
        var culture = CultureInfo.GetCultureInfo("fr-FR");
        ClockText.Text = DateTime.Now.ToString("ddd d MMM · HH:mm", culture);
    }
}
