using System.IO.Pipes;
using Microsoft.Win32;

namespace Vitrine.Services;

// « Mettre en widget (Vitrine) » dans le clic droit des applis, sur le bureau et dans l'explorateur.
internal static class ShellMenu
{
    internal const string Argument = "--raccourci";
    private const string Pipe = "Vitrine-Widgets-Soukoumi";
    private static readonly string[] Extensions = [".lnk", ".url", ".exe"];

    internal static void Register()
    {
        if (Store.Capture || Environment.ProcessPath is not { } exe) return;
        foreach (var extension in Extensions)
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\SystemFileAssociations\{extension}\shell\Vitrine");
            key.SetValue(null, "Mettre en widget (Vitrine)");
            key.SetValue("Icon", $"\"{exe}\"");
            using var command = key.CreateSubKey("command");
            command.SetValue(null, $"\"{exe}\" {Argument} \"%1\"");
        }
    }

    // Windows lance un second Vitrine : il transmet le chemin à celui qui tourne déjà, puis se ferme.
    internal static void Send(string path)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(2000);
            using var writer = new StreamWriter(pipe);
            writer.Write(path);
        }
        catch { }
    }

    internal static async void Listen(Action<string> received)
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(Pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                using var reader = new StreamReader(pipe);
                var path = await reader.ReadToEndAsync();
                if (File.Exists(path)) received(path);
            }
            catch { await Task.Delay(1000); }
        }
    }
}
