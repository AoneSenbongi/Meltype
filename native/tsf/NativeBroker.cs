// SPDX-License-Identifier: GPL-3.0-or-later
// Experimental broker for an in-process TSF frontend. Uses the existing Meltype controller.
using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Security.Principal;
using System.Text.Json;
using System.Security.AccessControl;
using System.Runtime.InteropServices;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;
using Meltype.Composition;
using Meltype.Input;
using Meltype.Config;
using Meltype.Detection;
using Meltype.Learning;
using System.Linq;

public static class MeltypeNativeBroker
{
    // 学習データの場所は常駐アプリ (Meltype.exe) とそろえる。起動側 (Host-NativeBroker.ps1) が
    // MELTYPE_DATA_DIR を常駐アプリのデータフォルダーに設定する。無ければ従来の %LOCALAPPDATA%\Meltype。
    private static readonly string DataDirectory =
        Environment.GetEnvironmentVariable("MELTYPE_DATA_DIR") is { Length: > 0 } dataDir ? dataDir
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meltype");
    private static readonly Lazy<PhraseHistory> Phrases = new(() => new PhraseHistory(Path.Combine(DataDirectory, "phrases.txt")));
    // Exact families observed in Windows 10 SearchApp and Windows 11 SearchHost tokens.
    public static string SearchPackageForBuild(int build) => build >= 22000
        ? "MicrosoftWindows.Client.CBS_cw5n1h2txyewy"
        : "Microsoft.Windows.Search_cw5n1h2txyewy";
    public static string SearchPackageSid => PackageSid(SearchPackageForBuild(Environment.OSVersion.Version.Build));
    [StructLayout(LayoutKind.Sequential)] private struct SecurityAttributes { public int Length; public IntPtr Descriptor; public int Inherit; }
    [DllImport("userenv",CharSet=CharSet.Unicode)] private static extern int DeriveAppContainerSidFromAppContainerName(string name,out IntPtr sid);
    [DllImport("advapi32")] private static extern IntPtr FreeSid(IntPtr sid);
    [DllImport("kernel32")] private static extern IntPtr LocalFree(IntPtr value);
    [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32",SetLastError=true)] private static extern IntPtr OpenProcess(uint rights,bool inherit,uint pid);
    [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr value);
    [DllImport("advapi32",SetLastError=true)] private static extern bool OpenProcessToken(IntPtr process,uint rights,out IntPtr token);
    [DllImport("advapi32",SetLastError=true)] private static extern bool GetTokenInformation(IntPtr token,int kind,IntPtr data,int length,out int needed);
    [DllImport("advapi32")] private static extern uint GetSecurityInfo(IntPtr value,int kind,uint info,out IntPtr owner,out IntPtr group,out IntPtr dacl,out IntPtr sacl,out IntPtr descriptor);
    [DllImport("advapi32")] private static extern uint GetSecurityDescriptorLength(IntPtr descriptor);
    [DllImport("advapi32",SetLastError=true)] private static extern bool GetSecurityDescriptorDacl(IntPtr descriptor,out bool present,out IntPtr dacl,out bool defaulted);
    [DllImport("advapi32")] private static extern uint SetSecurityInfo(IntPtr value,int kind,uint info,IntPtr owner,IntPtr group,IntPtr dacl,IntPtr sacl);
    [DllImport("advapi32",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string text,uint revision,out IntPtr descriptor,out uint bytes);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] private static extern IntPtr CreateNamedPipe(string name,uint mode,uint type,uint instances,uint output,uint input,uint timeout,ref SecurityAttributes attributes);
    [DllImport("kernel32",SetLastError=true)] private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint pid);

    public static string PackageSid(string name)
    {
        var result=DeriveAppContainerSidFromAppContainerName(name,out var sid);
        if(result<0) Marshal.ThrowExceptionForHR(result);
        try { return new SecurityIdentifier(sid).Value; } finally { FreeSid(sid); }
    }
    private static void GrantQuery(IntPtr handle,string packageSid,int rights)
    {
        var result=GetSecurityInfo(handle,6,4,out _,out _,out _,out _,out var descriptor);
        if(result!=0) throw new Win32Exception((int)result);
        try {
            var bytes=new byte[GetSecurityDescriptorLength(descriptor)];
            Marshal.Copy(descriptor,bytes,0,bytes.Length);
            var security=new RawSecurityDescriptor(bytes,0);
            if(security.DiscretionaryAcl==null) throw new UnauthorizedAccessException("Missing object ACL");
            security.DiscretionaryAcl.InsertAce(0,new CommonAce(AceFlags.None,AceQualifier.AccessAllowed,rights,new SecurityIdentifier(packageSid),false,null));
            bytes=new byte[security.BinaryLength]; security.GetBinaryForm(bytes,0);
            var updated=Marshal.AllocHGlobal(bytes.Length);
            try {
                Marshal.Copy(bytes,0,updated,bytes.Length);
                if(!GetSecurityDescriptorDacl(updated,out var present,out var acl,out _) || !present) throw new UnauthorizedAccessException("Missing updated ACL");
                result=SetSecurityInfo(handle,6,4,IntPtr.Zero,IntPtr.Zero,acl,IntPtr.Zero);
                if(result!=0) throw new Win32Exception((int)result);
            } finally { Marshal.FreeHGlobal(updated); }
        } finally { LocalFree(descriptor); }
    }
    public static void AllowSearchPeerQuery(string packageSid)
    {
        GrantQuery(GetCurrentProcess(),packageSid,0x1000);
        if(!OpenProcessToken(GetCurrentProcess(),0x60008,out var token)) throw new Win32Exception(Marshal.GetLastWin32Error());
        try { GrantQuery(token,packageSid,8); } finally { CloseHandle(token); }
    }
    public static NamedPipeServerStream CreateSearchListener(string name,bool first,string packageSid)
    {
        // 0x12019b excludes FILE_CREATE_PIPE_INSTANCE. Keep remote clients out.
        var user=WindowsIdentity.GetCurrent().User.Value;
        var sddl="D:P(A;;GA;;;"+user+")(A;;0x12019b;;;"+new SecurityIdentifier(packageSid).Value+")S:(ML;;NW;;;LW)";
        if(!ConvertStringSecurityDescriptorToSecurityDescriptor(sddl,1,out var descriptor,out _)) throw new Win32Exception(Marshal.GetLastWin32Error());
        try {
            var attributes=new SecurityAttributes {Length=Marshal.SizeOf<SecurityAttributes>(),Descriptor=descriptor};
            var raw=CreateNamedPipe(@"\\.\pipe\"+name,3|0x40000000u|(first?0x80000u:0),8,32,4096,4096,0,ref attributes);
            if(raw==new IntPtr(-1)) {
                var error=Marshal.GetLastWin32Error();
                if(error==5) throw new UnauthorizedAccessException("Pipe creation denied");
                throw new Win32Exception(error);
            }
            var handle=new SafePipeHandle(raw,true);
            try {return new NamedPipeServerStream(PipeDirection.InOut,true,false,handle);}
            catch {handle.Dispose();throw;}
        } finally {LocalFree(descriptor);}
    }
    public static async Task<NamedPipeServerStream> WaitForSearchListener(string name, bool first, string packageSid, CancellationToken stop)
    {
        while (true)
        {
            stop.ThrowIfCancellationRequested();
            try { return CreateSearchListener(name, first, packageSid); }
            catch (Win32Exception e) when (!first && e.NativeErrorCode == 231)
            {
                await Task.Delay(100, stop);
            }
        }
    }
    private static byte[] TokenInfo(IntPtr token,int kind)
    {
        GetTokenInformation(token,kind,IntPtr.Zero,0,out var needed);
        if(needed<=0) throw new Win32Exception(Marshal.GetLastWin32Error());
        var buffer=Marshal.AllocHGlobal(needed);
        try {
            if(!GetTokenInformation(token,kind,buffer,needed,out needed)) throw new Win32Exception(Marshal.GetLastWin32Error());
            // SID-bearing structures reference memory inside this buffer. Copy their SID,
            // not the pointer, before freeing the native token information.
            if(kind==1 || kind==25 || kind==31) return Encoding.ASCII.GetBytes(new SecurityIdentifier(Marshal.ReadIntPtr(buffer)).Value);
            var result=new byte[needed]; Marshal.Copy(buffer,result,0,needed); return result;
        } finally {Marshal.FreeHGlobal(buffer);}
    }
    public static bool IsTrustedClient(NamedPipeServerStream pipe,string packageSid)
    {
        IntPtr process=IntPtr.Zero,token=IntPtr.Zero;
        try {
            if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out var pid)) return false;
            process=OpenProcess(0x1000,false,pid);
            if(process==IntPtr.Zero || !OpenProcessToken(process,8,out token)) return false;
            if(Encoding.ASCII.GetString(TokenInfo(token,1))!=WindowsIdentity.GetCurrent().User.Value) return false;
            if(BitConverter.ToInt32(TokenInfo(token,29),0)!=0) return Encoding.ASCII.GetString(TokenInfo(token,31))==packageSid;
            var integrity=Encoding.ASCII.GetString(TokenInfo(token,25)).Split('-');
            return int.Parse(integrity[integrity.Length-1],System.Globalization.CultureInfo.InvariantCulture)>=8192;
        } catch(Win32Exception) {return false;}
        finally {if(token!=IntPtr.Zero)CloseHandle(token);if(process!=IntPtr.Zero)CloseHandle(process);}
    }
    public static string PipeName => "Meltype.NativeComposition." + WindowsIdentity.GetCurrent().User.Value;
    public static NamedPipeServerStream CreateListener(string name, bool first)
        => new NamedPipeServerStream(name, PipeDirection.InOut, 32, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | (first ? PipeOptions.FirstPipeInstance : 0));
    private sealed class Host : ICompositionHost
    {
        public readonly List<(int Kind, string Text)> Actions = new();
        public CompositionView View;
        public char Character;
        public int CurrentKey;
        public bool Shift, ReplayCurrent, Private;
        public bool Direct, DirectEnglishWord, SwitchedToJapanese;
        public string Before, ProcessName;
        public ReconversionSelection Selection;
        public readonly StringBuilder DirectReplay = new();
        public void CommitText(string text) => Actions.Add((1, text));
        public void Show(CompositionView view) { View = view; Actions.Add((0, view.Text)); }
        public void Hide() { View = null; Actions.Add((2, "")); }
        public void DeleteBackward(int count) {
            // The current key has not reached the application yet.
            if (ReplayCurrent) count--;
            ReplayCurrent = false;
            if (count < 0 || count > DirectReplay.Length) throw new InvalidDataException("Direct replay count");
            if (count > 0) Actions.Add((3, DirectReplay.ToString(0, count)));
            DirectReplay.Clear();
        }
        public void RecordDirectReplay(char c) => DirectReplay.Append(c);
        public void Replay(KeyEvent e) {
            if (e.Vk == 0x25 && CurrentKey != 0x25) {
                if (!e.IsUp) Actions.Add((4, "left"));
                return;
            }
            if (!e.IsUp && e.Vk is not (0x10 or 0x11 or 0x12 or >= 0xa0 and <= 0xa5)) ReplayCurrent = true;
        }
        public void Replay(MouseButtonEvent e) => throw new InvalidOperationException("Mouse replay is not used by TSF");
        public char? CharFromKey(KeyEvent e, bool shift) => Character == 0 ? null : Character;
        public bool IsShiftDown() => Shift;
        public void RequestSurroundingText(Action<string, string> callback) => callback(Before, null);
        public ReconversionSelection GetReconversionSelection() => Selection;
        public bool TryReplaceSelection(ReconversionSelection selection, string text) {
            if (!ReferenceEquals(selection, Selection)) return false;
            Selection = null; CommitText(text); return true;
        }
    }
    internal static async Task Serve(NamedPipeServerStream pipe, bool learning, CancellationToken stop, string packageSid)
    {
        using (pipe)
        {
            if(!IsTrustedClient(pipe,packageSid)) return;
            var host = new Host();
            var gate = new CaptureGate(() => { });

            var preferences = new Meltype.Config.InputPreferenceStore(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MeltypeNativeGoogle", "input-preferences.json"));
            var engine = preferences.Current.ConversionEngine;
            var settings = Settings.Load(Path.Combine(DataDirectory, "config.json"));
            var score = ScoreEngine.CreateDefault(new UserModel(Path.Combine(DataDirectory, "model.json")), () => settings,
                Path.Combine(DataDirectory, "dictionaries"));
            bool DirectDetection() => preferences.Current.DirectModeAutoDetect && settings.ForApp(host.ProcessName).DetectionLevel != DetectionLevel.Manual;
            Verdict ClassifyDirect(string letters, bool final) {
                var options = settings.Clone(); options.InputStyle = InputStyle.Romaji;
                var verdict = score.Evaluate(new DetectionInput(letters, letters.Select(c => (int)char.ToUpperInvariant(c)).ToArray(), final), options).Verdict;
                if (verdict == Verdict.Japanese && letters.Length >= 4 && WindowsSpellChecker.Shared.IsWord(letters.ToLowerInvariant()))
                    return final ? Verdict.English : Verdict.Undecided;
                return verdict;
            }
            bool FineClauses()
            {
                var current = preferences.Current;
                return current.ContextAssist == "Nazuna" && current.NazunaFineClauses;
            }
            using var converter = new NativeEngineConverter(engine, learning,
                () => !host.Private && preferences.Current.LearningEnabled, FineClauses);
            // 主変換の結果を、Meltype.exe の文脈補助 (Nazuna / Zenzai) で並べ替える。使えないときは主変換のまま
            var client = new ContextAssistClient(nativeBroker: true);
            var assist = new ContextAssistConverter(converter, converter.Candidates, client, () => !host.Private && preferences.Current.ContextAssist == "Nazuna", () => preferences.Current.ContextAssist);
            var endpoint = Environment.GetEnvironmentVariable("MELTYPE_CONTEXT_ENDPOINT");
            using var evaluator = string.IsNullOrEmpty(endpoint) ? null : new ZenzContextEvaluator(new Uri(endpoint));
            var userDictionary = new UserDictionary(Path.Combine(DataDirectory, "userdict.txt"));
            var history = new ConversionHistory(Path.Combine(DataDirectory, "conversions.json"));
            var snippets = new NativeSnippetSession(() => new SnippetStore(Path.Combine(DataDirectory, "snippets.json")), host);
            var controller = new CompositionController(gate, engine == "CoreV2" ? CompositionDetector.CreateNative() : CompositionDetector.CreateDefault(legacyGoogleConversion: engine == "Google"), assist, host,
                new CompositionOptions { FullWidthCommaPeriod = true, Comma = () => preferences.Current.Comma[0],
                    ContextEvaluator = evaluator, ContextCandidates = converter.CachedCandidates,
                    RomanEvaluator = new NativeContextEvaluator(evaluator, client, () => !host.Private && preferences.Current.ContextAssist == "Nazuna"),
                    RomanConverter = converter,
                    AllowLanguageReview = reading => !host.Private && userDictionary.Lookup(reading).Count == 0,
                    KnownEnglishForTypoReview = word => WindowsSpellChecker.Shared.IsWord(word) || WindowsSpellChecker.Shared.AutoCorrection(word) is not null,
                    CorrectTypos = () => settings.CorrectTypos,
                    Period = () => preferences.Current.Period[0], LearningEnabled = () => learning && preferences.Current.LearningEnabled,
                    Learning = () => !host.Private, ShowTypedKeys = () => settings.ShowTypedKeys,
                    LiveConversion = () => true, LiveAssistBudgetMs = 60,
                    ConversionLearned = (reading, chosen, candidates, left, right) => AssistLearningLog.Append(Path.Combine(DataDirectory, "assist-learning.jsonl"), reading, chosen, candidates, left, right),
                    MoreCandidates = assist.Candidates, AutoCorrect = () => false,
                    Predictor = new Predictor(Phrases.Value, userDictionary, history),
                    Predictions = () => true, TabConversion = () => preferences.Current.TabConversion,
                    CalculatorCandidates = () => preferences.Current.CalculatorCandidates,
                    EscStepsBack = () => preferences.Current.EscStepsBack,
                    EscRevertsSelectedClause = () => preferences.Current.EscRevertsSelectedClause,
                    EnterCommitsAsShown = () => preferences.Current.EnterCommitsAsShown,
                    AlphanumericKeyStartsAsTyped = () => preferences.Current.AlphanumericKeyStartsAsTyped,
                    FunctionKeysAffectSelectedClause = () => preferences.Current.FunctionKeysAffectSelectedClause,
                    ShiftSpaceHalfWidth = () => preferences.Current.ShiftSpaceHalfWidth,
                    FullWidthParentheses = () => preferences.Current.FullWidthParentheses,
                    FullWidthSlash = () => preferences.Current.FullWidthSlash,
                    SquareBrackets = () => preferences.Current.SquareBrackets,
                    CursorIntoBrackets = () => preferences.Current.CursorIntoBrackets,
                    EnglishFirstInput = () => preferences.Current.EnglishFirstInput,
                    ControlKeyBindings = () => preferences.Current.ControlKeyBindings,
                    DirectMode = () => host.Direct, ClassifyDirect = ClassifyDirect,
                    DirectDecided = japanese => { host.Direct = !japanese; host.DirectEnglishWord = !japanese; host.SwitchedToJapanese |= japanese; },
                    DirectHoldCleared = () => host.DirectReplay.Clear() });

            void DispatchKey(int vk, int scan, bool up, long time)
            {
                gate.OnKey(new KeyEvent(vk, scan, false, up, false, time), e => !e.IsUp);
                controller.Pump();
            }

            void HandleKey(int vk, int scan, int flags, long time)
            {
                bool up = (flags & 1) != 0;
                var wasDirect = host.Direct;
                host.Direct = (flags & 8) != 0;
                if (wasDirect && !host.Direct)
                {
                    controller.AbandonDirectHold();
                    host.DirectEnglishWord = false;
                }
                if (host.Direct && host.DirectEnglishWord && host.Character != 0 &&
                    !char.IsAsciiLetterOrDigit(host.Character) && host.Character is not ('@' or '_'))
                    host.DirectEnglishWord = false;

                var hadSnippet = snippets.Active;
                if (host.Direct && (!DirectDetection() || host.DirectEnglishWord))
                {
                    host.ReplayCurrent = true;
                    return;
                }
                if (!host.Direct && (hadSnippet || host.View == null) &&
                    snippets.Handle(vk, host.Character, up, (flags & 4) != 0)) return;
                if ((hadSnippet && vk is 0x20 or 0x09) || (!hadSnippet && host.View == null && host.Character == ';'))
                {
                    host.ReplayCurrent = true;
                    return;
                }

                DispatchKey(vk, scan, up, time);
                if (host.Direct && host.ReplayCurrent && !up)
                {
                    DispatchKey(vk, scan, true, time);
                    host.ReplayCurrent = true;
                }
            }

            void UpdateDirectContext(string text, bool moved)
            {
                if (moved || (host.DirectReplay.Length > 0 && !text.EndsWith(host.DirectReplay.ToString(), StringComparison.Ordinal)))
                {
                    controller.AbandonDirectHold();
                    controller.ResetContext();
                    host.DirectEnglishWord = false;
                }
                host.Before = text;
            }

            void Reconvert(string text, long time)
            {
                if (controller.IsComposing || snippets.Active || string.IsNullOrWhiteSpace(text))
                {
                    host.ReplayCurrent = true;
                    return;
                }
                string reading;
                try { reading = text.All(c => c is >= ' ' and <= '~') ? text : converter.Reading(text); }
                catch { reading = null; }
                if (string.IsNullOrWhiteSpace(reading))
                {
                    host.ReplayCurrent = true;
                    return;
                }
                host.Selection = new ReconversionSelection(text, reading);
                host.Character = '\0';
                host.Direct = false;
                DispatchKey(0x1c, 0, false, time);
                DispatchKey(0x1c, 0, true, time);
            }

            var request = new byte[32];
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    await pipe.ReadExactlyAsync(request, stop);
                    using var input = new BinaryReader(new MemoryStream(request), Encoding.Unicode);
                    if (input.ReadInt32() != 1) throw new InvalidDataException("Protocol version");
                    var operation = input.ReadInt32();
                    var vk = input.ReadInt32();
                    host.CurrentKey = vk;
                    var scan = input.ReadInt32();
                    host.Character = (char)input.ReadInt32();
                    var flags = input.ReadInt32();
                    host.Private = (flags & 64) != 0;
                    var time = input.ReadInt64();
                    host.Shift = (flags & 2) != 0;
                    host.Actions.Clear();
                    host.ReplayCurrent = false;
                    host.SwitchedToJapanese = false;
                    switch (operation)
                    {
                        case 0:
                            HandleKey(vk, scan, flags, time);
                            break;
                        case 1:
                            snippets.Commit();
                            controller.CommitPending();
                            break;
                        case 2:
                            host.ProcessName = await ReadContext(pipe, host.Character, stop);
                            settings = Settings.Load(Path.Combine(DataDirectory, "config.json"));
                            break;
                        case 3:
                            Reconvert(await ReadContext(pipe, host.Character, stop), time);
                            break;
                        case 4:
                            UpdateDirectContext(await ReadContext(pipe, host.Character, stop), (flags & 16) != 0);
                            break;
                        case 5:
                            controller.PollContextEvaluation(Environment.TickCount64);
                            break;
                        default:
                            throw new InvalidDataException("Operation");
                    }
                    await WriteReply(pipe, host, operation == 2 && DirectDetection(),
                        controller.ContextEvaluationPending, (flags & 32) != 0, stop);
                }
            }
            catch (Exception e) when (e is IOException || e is OperationCanceledException) { }
            catch (Exception e) { Console.Error.WriteLine("Native broker client error: " + e.GetType().Name); }
            finally { controller.Reset(); }
            // A disconnected client has no submit/learning operation. Its controller is discarded.
        }
    }

    private static async Task<string> ReadContext(NamedPipeServerStream pipe, int length, CancellationToken stop)
    {
        if (length > 4096) throw new InvalidDataException("Context too large");
        var bytes = new byte[length * 2];
        await pipe.ReadExactlyAsync(bytes, stop);
        return Encoding.Unicode.GetString(bytes);
    }

    private static async Task WriteReply(NamedPipeServerStream pipe, Host host, bool directDetection,
        bool evaluationPending, bool includeTyped, CancellationToken stop)
    {
        using var buffer = new MemoryStream();
        using (var output = new BinaryWriter(buffer, Encoding.Unicode, leaveOpen: true))
        {
            output.Write((host.ReplayCurrent ? 1 : 0) | (host.SwitchedToJapanese ? 2 : 0) | (directDetection ? 4 : 0) | (evaluationPending ? 8 : 0));
            output.Write(host.Actions.Count);
            foreach (var action in host.Actions)
            {
                output.Write(action.Kind);
                WriteText(output, action.Text);
            }
            WriteCandidateView(output, host.View, includeTyped);
        }
        if (buffer.Length > 1048576) throw new InvalidDataException("Response too large");
        var payload = buffer.ToArray();
        await pipe.WriteAsync(BitConverter.GetBytes(payload.Length), stop);
        await pipe.WriteAsync(payload, stop);
        await pipe.FlushAsync(stop);
    }

    // Keep protocol v1: TSF draws either Google conversion candidates or typing predictions.
    public static void WriteCandidateView(BinaryWriter output, CompositionView view, bool includeTyped = false)
    {
        var predicting = view?.Converting != true && view?.Predictions?.Count > 0;
        var candidates = predicting ? view.Predictions : view?.Converting == true ? view.Candidates : null;
        var count = Math.Min(candidates?.Count ?? 0, 256);
        var typed = includeTyped && view?.Typed is { } raw && raw != view.Text ? raw : "";
        output.Write(((view?.Converting == true || predicting) && count > 0) || typed.Length > 0 ? 1 : 0);
        output.Write(predicting ? view.SelectedPrediction : view?.SelectedIndex ?? -1);
        output.Write(count);
        for (var i = 0; i < count; i++) WriteText(output, candidates[i]);
        if (includeTyped) WriteText(output, typed);
    }
    private static void WriteText(BinaryWriter writer, string value)
    {
        var bytes = Encoding.Unicode.GetBytes(value);
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }
    public static void Run(bool learning)
    {
        var preferences = new InputPreferenceStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MeltypeNativeGoogle", "input-preferences.json"));
        using var assist = new Meltype.ContextAssistServer(() =>
        {
            var settings = Settings.Load(Path.Combine(DataDirectory, "config.json"));
            settings.ContextAssist = preferences.Current.ContextAssist switch
            {
                "Nazuna" => ContextAssist.Nazuna,
                "Zenzai" => ContextAssist.Zenzai,
                _ => ContextAssist.None,
            };
            return settings;
        }, nativeBroker: true);
        assist.Start();
        using var stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\" + PipeName + ".Stop");
        stopEvent.Reset();
        using var cancellation = new CancellationTokenSource();
        var waiter = ThreadPool.RegisterWaitForSingleObject(stopEvent, (_, _) => cancellation.Cancel(), null, -1, true);
        try { RunAsync(learning, cancellation.Token).GetAwaiter().GetResult(); }
        finally { waiter.Unregister(null); }
    }
    private static async Task RunAsync(bool learning, CancellationToken stop)
    {
        var searchSid=SearchPackageSid;
        AllowSearchPeerQuery(searchSid);
        var connections = new List<Task>();
        var first = true;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var pipe = await WaitForSearchListener(PipeName, first, searchSid, stop);
                first = false;
                try { await pipe.WaitForConnectionAsync(stop); }
                catch { pipe.Dispose(); throw; }
                connections.RemoveAll(t => t.IsCompleted);
                connections.Add(Task.Run(() => Serve(pipe, learning, stop, searchSid)));
            }
        }
        catch (OperationCanceledException) { }
        await Task.WhenAll(connections);
    }
}
