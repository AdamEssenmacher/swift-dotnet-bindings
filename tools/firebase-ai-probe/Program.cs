// Copyright (c) 2026 Justin Wojciechowski.
// Licensed under the MIT License.

using Firebase.Core;
using FirebaseAILogic;
#if IOS
using UIKit;
using Foundation;

UIApplication.Main(args, null, typeof(ProbeDelegate));

[Register("ProbeScene")]
class ProbeScene : UIWindowSceneDelegate { }

[Register("ProbeDelegate")]
class ProbeDelegate : UIApplicationDelegate
{
    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "result.txt");
        try
        {
            File.WriteAllText(path, Probe.Run());
        }
        catch (Exception error)
        {
            File.WriteAllText(path, error.ToString());
        }
        return true;
    }
}
#else
Console.WriteLine(Probe.Run());
#endif

static class Probe
{
    internal static string Run()
    {
        using var options = new Options("1:123456789000:ios:abcdef1234567890", "123456789000")
        {
            ProjectId = "demo-offline",
            ApiKey = "offline-placeholder",
            BundleId = "org.example.bindingprobe20261230"
        };
        App.Configure("probe", options);
        var app = App.From("probe") ?? throw new Exception("Missing named app");
        using var backend = Backend.GetGoogleAI();
        using var ai = FirebaseAI.GetFirebaseAI(app, backend, false);
        using var model = ai.GenerativeModel("gemini-2.5-flash");
        using var chat = model.StartChat();
        // The native request starts on first pull. Do not submit a prompt.
        var content = Array.Empty<ModelContent>();
        var stream = model.GenerateContentStream(content);
        var chatStream = chat.SendMessageStream(content);
        return $"PASS named app, factory, model, chat and lazy streams ({stream.GetType().Name}, {chatStream.GetType().Name})";
    }
}
