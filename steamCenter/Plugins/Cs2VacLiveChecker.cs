using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace steamCenter.Plugins
{
    public sealed record VacLiveStatus
    {
        public bool Success { get; init; }
        public string Error { get; init; } = "";
        public uint AccountId32 { get; init; }
        public bool HasPenalty { get; init; }
        public bool IsVacLive { get; init; }
        public int PenaltyReason { get; init; }
        public long PenaltySeconds { get; init; }
        public DateTimeOffset? CooldownUntil { get; init; }
        public int PremierRating { get; init; }
        public int PremierWins { get; init; }
        public int ProfileLevel { get; init; }
        public int ProfileXp { get; init; } = -1;

        public bool HasCs2Stats => ProfileLevel > 0 || PremierRating > 0 || ProfileXp >= 0;

        public bool IsActivePenalty =>
            HasPenalty && CooldownUntil.HasValue && CooldownUntil.Value > DateTimeOffset.UtcNow;

        public string FormatSummary()
        {
            if (!Success)
                return string.IsNullOrWhiteSpace(Error) ? "VAC Live: ошибка" : $"VAC Live: {Error}";

            if (!IsActivePenalty || !CooldownUntil.HasValue)
                return "CS2: Чист";

            return VacLiveCacheService.FormatRemainingSummary(IsVacLive, CooldownUntil.Value);
        }

        public string FormatTooltip()
        {
            if (!Success)
                return Error;

            if (!IsActivePenalty || !CooldownUntil.HasValue)
                return "CS2 Game Coordinator: блокировки и кулдауны отсутствуют";

            return VacLiveCacheService.FormatRemainingTooltip(IsVacLive, CooldownUntil.Value, PenaltyReason, DateTimeOffset.UtcNow);
        }
    }

    /// <summary>
    /// Проверка VAC Live / CS2 кулдаунов напрямую через steamclient64.dll (SteamClient020 + SteamGameCoordinator001).
    /// Запускается в изолированном дочернем процессе (--check-vac-live), чтобы SteamAppId=730 не оставался в основном процессе UI.
    /// </summary>
    public static class Cs2VacLiveChecker
    {
        public const string CliFlag = "--check-vac-live";

        private const uint ProtobufFlag = 0x80000000;
        private const uint MsgGcClientHello = 4006;
        private const uint MsgGcClientWelcome = 4004;
        private const uint MsgClientRequestPlayersProfile = 9127;
        private const uint MsgClientRequestPlayersProfileResponse = 9128;
        private const uint MsgPlayersProfile = 9194;
        private const uint MsgMatchmakingGc2ClientHello = 9103;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate nint CreateInterfaceFn([MarshalAs(UnmanagedType.LPStr)] string name, out int returnCode);

        // ISteamClient020 vtable delegates
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int CreateSteamPipeFn(nint thisPtr);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool BReleaseSteamPipeFn(nint thisPtr, int hSteamPipe);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int ConnectToGlobalUserFn(nint thisPtr, int hSteamPipe);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void ReleaseUserFn(nint thisPtr, int hSteamPipe, int hSteamUser);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate nint GetISteamGenericInterfaceFn(
            nint thisPtr,
            int hSteamUser,
            int hSteamPipe,
            [MarshalAs(UnmanagedType.LPStr)] string version);

        // ISteamGameCoordinator001 vtable delegates
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int GcSendMessageFn(nint thisPtr, uint unMsgType, nint pubData, uint cubData);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool GcIsMessageAvailableFn(nint thisPtr, out uint pcubMsgSize);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int GcRetrieveMessageFn(
            nint thisPtr,
            out uint punMsgType,
            nint pubDest,
            uint cubDest,
            out uint pcubMsgSize);

        public static uint GetActiveSteamAccountId32()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
                if (key?.GetValue("ActiveUser") is int activeUser && activeUser > 0)
                    return unchecked((uint)activeUser);
                if (key?.GetValue("ActiveUser") is uint activeUserU && activeUserU > 0)
                    return activeUserU;
            }
            catch
            {
                // ignore
            }
            return 0;
        }

        public static async Task<VacLiveStatus> CheckViaSubprocessAsync(
            uint accountId32,
            string? steamPath,
            CancellationToken cancellationToken = default)
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                return new VacLiveStatus
                {
                    Success = false,
                    AccountId32 = accountId32,
                    Error = "Не найден путь к исполняемому файлу"
                };
            }

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add(CliFlag);
            psi.ArgumentList.Add(accountId32.ToString());
            if (!string.IsNullOrWhiteSpace(steamPath))
                psi.ArgumentList.Add(steamPath);

            using var proc = Process.Start(psi);
            if (proc == null)
            {
                return new VacLiveStatus
                {
                    Success = false,
                    AccountId32 = accountId32,
                    Error = "Не удалось запустить дочерний процесс проверки"
                };
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));

            try
            {
                var stdout = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token).ConfigureAwait(false);
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

                var trimmed = stdout.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    var parsed = JsonSerializer.Deserialize<VacLiveStatus>(trimmed);
                    if (parsed != null)
                        return parsed;
                }

                var stderr = await proc.StandardError.ReadToEndAsync(CancellationToken.None).ConfigureAwait(false);
                return new VacLiveStatus
                {
                    Success = false,
                    AccountId32 = accountId32,
                    Error = string.IsNullOrWhiteSpace(stderr) ? "Пустой ответ от GC" : stderr.Trim()
                };
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                return new VacLiveStatus
                {
                    Success = false,
                    AccountId32 = accountId32,
                    Error = cancellationToken.IsCancellationRequested ? "Отменено" : "Таймаут ответа CS2 GC"
                };
            }
        }

        /// <summary>Точка входа для дочернего процесса (--check-vac-live).</summary>
        public static int RunCliMode(string[] args)
        {
            uint accountId32 = 0;
            if (args.Length >= 2)
                uint.TryParse(args[1], out accountId32);

            string? steamPath = args.Length >= 3 && !args[2].StartsWith("--") ? args[2] : null;
            bool debug = args.Any(a => a == "--debug");
            if (accountId32 == 0)
                accountId32 = GetActiveSteamAccountId32();

            var status = QueryCurrentSessionGc(accountId32, steamPath, debug);
            Console.WriteLine(JsonSerializer.Serialize(status));
            return status.Success ? 0 : 1;
        }

        public static VacLiveStatus QueryCurrentSessionGc(uint accountId32, string? steamPath = null, bool debug = false)
        {
            if (accountId32 == 0)
            {
                return new VacLiveStatus
                {
                    Success = false,
                    AccountId32 = 0,
                    Error = "Steam не запущен или не выполнен вход в аккаунт"
                };
            }

            var dllPath = ResolveSteamClientDllPath(steamPath);
            if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
            {
                return new VacLiveStatus
                {
                    Success = false,
                    AccountId32 = accountId32,
                    Error = "Не найден steamclient64.dll"
                };
            }

            // Необходимо для подключения SteamGameCoordinator001 к CS2 (AppID 730)
            Environment.SetEnvironmentVariable("SteamAppId", "730");
            Environment.SetEnvironmentVariable("SteamGameId", "730");

            nint libHandle = nint.Zero;
            nint steamClient = nint.Zero;
            int pipe = 0;
            int user = 0;

            try
            {
                // Добавляем каталог Steam в PATH для зависимых DLL
                var steamDir = Path.GetDirectoryName(dllPath);
                if (!string.IsNullOrEmpty(steamDir))
                {
                    var currentPath = Environment.GetEnvironmentVariable("PATH") ?? "";
                    if (!currentPath.Contains(steamDir, StringComparison.OrdinalIgnoreCase))
                        Environment.SetEnvironmentVariable("PATH", steamDir + ";" + currentPath);
                }

                libHandle = NativeLibrary.Load(dllPath);
                if (!NativeLibrary.TryGetExport(libHandle, "CreateInterface", out var createInterfaceAddr))
                {
                    return new VacLiveStatus
                    {
                        Success = false,
                        AccountId32 = accountId32,
                        Error = "В steamclient64.dll не найден экспорт CreateInterface"
                    };
                }

                var createInterface = Marshal.GetDelegateForFunctionPointer<CreateInterfaceFn>(createInterfaceAddr);
                steamClient = createInterface("SteamClient020", out _);
                if (steamClient == nint.Zero)
                {
                    return new VacLiveStatus
                    {
                        Success = false,
                        AccountId32 = accountId32,
                        Error = "Не удалось получить интерфейс SteamClient020"
                    };
                }

                var createPipe = GetVTableMethod<CreateSteamPipeFn>(steamClient, 0);
                var connectGlobalUser = GetVTableMethod<ConnectToGlobalUserFn>(steamClient, 2);
                var getGenericInterface = GetVTableMethod<GetISteamGenericInterfaceFn>(steamClient, 12);

                pipe = createPipe(steamClient);
                if (pipe == 0)
                {
                    return new VacLiveStatus
                    {
                        Success = false,
                        AccountId32 = accountId32,
                        Error = "CreateSteamPipe вернул 0 (запущен ли Steam?)"
                    };
                }

                user = connectGlobalUser(steamClient, pipe);
                if (user == 0)
                {
                    return new VacLiveStatus
                    {
                        Success = false,
                        AccountId32 = accountId32,
                        Error = "ConnectToGlobalUser вернул 0 (нет активной сессии Steam)"
                    };
                }

                var gc = getGenericInterface(steamClient, user, pipe, "SteamGameCoordinator001");
                if (gc == nint.Zero)
                {
                    return new VacLiveStatus
                    {
                        Success = false,
                        AccountId32 = accountId32,
                        Error = "Не удалось получить SteamGameCoordinator001"
                    };
                }

                return QueryGcSession(gc, accountId32, debug);
            }
            catch (Exception ex)
            {
                return new VacLiveStatus
                {
                    Success = false,
                    AccountId32 = accountId32,
                    Error = ex.Message
                };
            }
            finally
            {
                if (steamClient != nint.Zero)
                {
                    try
                    {
                        if (user != 0 && pipe != 0)
                            GetVTableMethod<ReleaseUserFn>(steamClient, 4)(steamClient, pipe, user);
                    }
                    catch { }

                    try
                    {
                        if (pipe != 0)
                            GetVTableMethod<BReleaseSteamPipeFn>(steamClient, 1)(steamClient, pipe);
                    }
                    catch { }
                }

                if (libHandle != nint.Zero)
                {
                    try { NativeLibrary.Free(libHandle); } catch { }
                }
            }
        }

        private static VacLiveStatus QueryGcSession(nint gc, uint accountId32, bool debug = false)
        {
            var sendMessage = GetVTableMethod<GcSendMessageFn>(gc, 0);
            var isAvailable = GetVTableMethod<GcIsMessageAvailableFn>(gc, 1);
            var retrieveMessage = GetVTableMethod<GcRetrieveMessageFn>(gc, 2);

            // 1. Отправляем ClientHello (4006)
            var helloPacket = BuildClientHelloPacket();
            if (!SendGcPacket(sendMessage, gc, MsgGcClientHello | ProtobufFlag, helloPacket))
            {
                return new VacLiveStatus
                {
                    Success = false,
                    AccountId32 = accountId32,
                    Error = "Ошибка отправки GCClientHello"
                };
            }

            // 2. Отправляем запрос блокировок/кулдаунов (9194 с payload 0A 02 30 0B 0A 02 30 0C, как в SteamGlass) и профиля (9127)
            var profileReqPacket = BuildRequestPlayersProfilePacket(accountId32);
            var cooldownReqPacket = BuildCooldownQueryPacket();
            SendGcPacket(sendMessage, gc, MsgPlayersProfile | ProtobufFlag, cooldownReqPacket);
            SendGcPacket(sendMessage, gc, MsgClientRequestPlayersProfile | ProtobufFlag, profileReqPacket);

            var sw = Stopwatch.StartNew();
            var lastResendMs = 0L;
            bool welcomeReceived = false;
            long welcomeAtMs = 0;
            VacLiveStatus? welcomeStatus = null;
            VacLiveStatus? prof9128Status = null;
            VacLiveStatus? prof9194Status = null;
            var recvBuffer = Marshal.AllocHGlobal(65536);

            try
            {
                while (sw.ElapsedMilliseconds < 15000)
                {
                    if (isAvailable(gc, out uint msgSize))
                    {
                        int res = retrieveMessage(gc, out uint rawMsgType, recvBuffer, 65536, out uint actualSize);
                        if (res == 0 && actualSize >= 8)
                        {
                            uint msgId = rawMsgType & ~ProtobufFlag;
                            int payloadLen = (int)actualSize - 8;
                            byte[] payload = new byte[payloadLen];
                            if (payloadLen > 0)
                                Marshal.Copy(recvBuffer + 8, payload, 0, payloadLen);

                            if (debug)
                                Console.Error.WriteLine($"[GC] msgId={msgId} len={payloadLen} hex={Convert.ToHexString(payload)}");

                            if (msgId == MsgGcClientWelcome)
                            {
                                welcomeReceived = true;
                                welcomeAtMs = sw.ElapsedMilliseconds;
                                if (TryParseClientWelcome(payload, accountId32, out var ws))
                                    welcomeStatus = ws;

                                SendGcPacket(sendMessage, gc, MsgPlayersProfile | ProtobufFlag, cooldownReqPacket);
                                SendGcPacket(sendMessage, gc, MsgClientRequestPlayersProfile | ProtobufFlag, profileReqPacket);
                            }
                            else if (msgId == MsgClientRequestPlayersProfileResponse)
                            {
                                if (TryParsePlayersProfile9128(payload, accountId32, out var p9128))
                                    prof9128Status = MergeStatuses(prof9128Status, p9128);
                            }
                            else if (msgId == MsgPlayersProfile)
                            {
                                if (TryParsePlayersProfile(payload, accountId32, out var p9194))
                                    prof9194Status = MergeStatuses(prof9194Status, p9194);
                            }
                            else if (msgId == MsgMatchmakingGc2ClientHello)
                            {
                                if (TryParseMatchmakingHello(payload, accountId32, out var mmParsed))
                                    welcomeStatus = MergeStatuses(welcomeStatus, mmParsed);
                            }

                            if (welcomeReceived && prof9128Status != null && (welcomeStatus != null || prof9194Status != null))
                            {
                                var done = MergeStatuses(welcomeStatus, MergeStatuses(prof9194Status, prof9128Status));
                                if (done != null && (done.HasPenalty || sw.ElapsedMilliseconds - welcomeAtMs > 800))
                                    return done;
                            }
                        }
                        continue;
                    }

                    // Ждём 4004 (ClientWelcome) обязательно, т.к. именно в нём приходит VAC Live
                    if (welcomeReceived && sw.ElapsedMilliseconds - welcomeAtMs > 1500)
                    {
                        var combined = MergeStatuses(welcomeStatus, MergeStatuses(prof9194Status, prof9128Status));
                        if (combined != null)
                            return combined;
                    }

                    if (!welcomeReceived && sw.ElapsedMilliseconds - lastResendMs > 2500)
                    {
                        lastResendMs = sw.ElapsedMilliseconds;
                        SendGcPacket(sendMessage, gc, MsgGcClientHello | ProtobufFlag, helloPacket);
                        SendGcPacket(sendMessage, gc, MsgPlayersProfile | ProtobufFlag, cooldownReqPacket);
                        SendGcPacket(sendMessage, gc, MsgClientRequestPlayersProfile | ProtobufFlag, profileReqPacket);
                    }

                    Thread.Sleep(50);
                }

                var fallback = MergeStatuses(welcomeStatus, MergeStatuses(prof9194Status, prof9128Status));
                if (fallback != null)
                    return fallback;

                return new VacLiveStatus
                {
                    Success = false,
                    AccountId32 = accountId32,
                    Error = welcomeReceived
                        ? "CS2 GC не вернул данные профиля (истёк таймаут)"
                        : "CS2 GC не ответил на приветствие"
                };
            }
            finally
            {
                Marshal.FreeHGlobal(recvBuffer);
            }
        }

        private static bool SendGcPacket(GcSendMessageFn sendFn, nint gc, uint msgType, byte[] packet)
        {
            var ptr = Marshal.AllocHGlobal(packet.Length);
            try
            {
                Marshal.Copy(packet, 0, ptr, packet.Length);
                return sendFn(gc, msgType, ptr, (uint)packet.Length) == 0;
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        private static byte[] BuildCooldownQueryPacket()
        {
            // 8-байтный заголовок GC Protobuf (9194 | 0x80000000) + 0A 02 30 0B 0A 02 30 0C
            var buf = new byte[16];
            BitConverter.TryWriteBytes(buf.AsSpan(0, 4), MsgPlayersProfile | ProtobufFlag);
            BitConverter.TryWriteBytes(buf.AsSpan(4, 4), 0);
            buf[8] = 0x0A; buf[9] = 0x02; buf[10] = 0x30; buf[11] = 0x0B;
            buf[12] = 0x0A; buf[13] = 0x02; buf[14] = 0x30; buf[15] = 0x0C;
            return buf;
        }

        private static byte[] BuildClientHelloPacket()
        {
            // 8-байтный заголовок GC Protobuf (msgType + headerSize=0) + 4 байта payload (как в SteamGlass)
            var buf = new byte[12];
            BitConverter.TryWriteBytes(buf.AsSpan(0, 4), MsgGcClientHello | ProtobufFlag);
            BitConverter.TryWriteBytes(buf.AsSpan(4, 4), 0);
            buf[8] = 0x08;
            buf[9] = 0x8A;
            buf[10] = 0x8B;
            buf[11] = 0x7A;
            return buf;
        }

        private static byte[] BuildRequestPlayersProfilePacket(uint accountId32)
        {
            using var ms = new MemoryStream(24);
            Span<byte> header = stackalloc byte[8];
            BitConverter.TryWriteBytes(header[..4], MsgClientRequestPlayersProfile | ProtobufFlag);
            BitConverter.TryWriteBytes(header[4..8], 0);
            ms.Write(header);

            // field 3 (varint): account_id
            ms.WriteByte(0x18);
            WriteVarint(ms, accountId32);
            // field 4 (varint): request_level = 32
            ms.WriteByte(0x20);
            ms.WriteByte(0x20);
            return ms.ToArray();
        }

        private static void WriteVarint(Stream stream, ulong value)
        {
            while (value >= 0x80)
            {
                stream.WriteByte((byte)((value & 0x7F) | 0x80));
                value >>= 7;
            }
            stream.WriteByte((byte)value);
        }

        private static bool TryParsePlayersProfile(byte[] payload, uint targetAccountId32, out VacLiveStatus status)
        {
            status = new VacLiveStatus { Success = true, AccountId32 = targetAccountId32 };
            int pos = 0;

            while (TryReadTag(payload, ref pos, out int field, out int wireType))
            {
                if (field == 1 && wireType == 2)
                {
                    var sub = ReadBytes(payload, ref pos);
                    if (TryParseProfileEntry(sub, targetAccountId32, out var entryStatus))
                    {
                        status = entryStatus;
                        return true;
                    }
                }
                else
                {
                    SkipField(payload, ref pos, wireType);
                }
            }

            return false;
        }

        private static bool TryParseProfileEntry(ReadOnlySpan<byte> sub, uint targetAccountId32, out VacLiveStatus status)
        {
            status = default!;
            int pos = 0;
            uint accountId = 0;
            ulong field2Val = 0;
            int field3Reason = 0;
            uint field6Type = 0;

            while (TryReadTag(sub, ref pos, out int field, out int wireType))
            {
                switch (field)
                {
                    case 1 when wireType == 0:
                        accountId = (uint)ReadVarint(sub, ref pos);
                        break;
                    case 2 when wireType == 0:
                        field2Val = ReadVarint(sub, ref pos);
                        break;
                    case 3 when wireType == 0:
                        field3Reason = (int)ReadVarint(sub, ref pos);
                        break;
                    case 6 when wireType == 0:
                        field6Type = (uint)ReadVarint(sub, ref pos);
                        break;
                    default:
                        SkipField(sub, ref pos, wireType);
                        break;
                }
            }

            if (field6Type != 11 || accountId == 0 || (targetAccountId32 != 0 && accountId != targetAccountId32))
                return false;

            DateTimeOffset? until = null;
            long seconds = 0;
            if (field2Val > 0)
            {
                if (field2Val > 1_000_000_000)
                {
                    until = DateTimeOffset.FromUnixTimeSeconds((long)field2Val);
                    seconds = Math.Max(0, (long)(until.Value - DateTimeOffset.UtcNow).TotalSeconds);
                }
                else
                {
                    seconds = (long)field2Val;
                    until = DateTimeOffset.UtcNow.AddSeconds(seconds);
                }
            }

            bool hasPenalty = until.HasValue && until.Value > DateTimeOffset.UtcNow;
            // VAC Live в CS2 имеет длительные блокировки (обычно 20ч+ / 24ч / 7д / 180д) или коды причины VAC Live / Overwatch (10, 14, 20, 21)
            bool isVacLive = hasPenalty && (field3Reason is 10 or 14 or 20 or 21 || seconds >= 86400 * 14);

            status = new VacLiveStatus
            {
                Success = true,
                AccountId32 = accountId,
                HasPenalty = hasPenalty,
                IsVacLive = isVacLive,
                PenaltyReason = field3Reason,
                PenaltySeconds = seconds,
                CooldownUntil = until
            };
            return true;
        }

        private static VacLiveStatus? MergeStatuses(VacLiveStatus? primary, VacLiveStatus? secondary)
        {
            if (primary == null) return secondary;
            if (secondary == null) return primary;

            return primary with
            {
                Success = primary.Success || secondary.Success,
                HasPenalty = primary.HasPenalty || secondary.HasPenalty,
                IsVacLive = primary.IsVacLive || secondary.IsVacLive,
                PenaltyReason = primary.PenaltyReason != 0 ? primary.PenaltyReason : secondary.PenaltyReason,
                PenaltySeconds = primary.PenaltySeconds > 0 ? primary.PenaltySeconds : secondary.PenaltySeconds,
                CooldownUntil = primary.CooldownUntil ?? secondary.CooldownUntil,
                PremierRating = primary.PremierRating > 0 ? primary.PremierRating : secondary.PremierRating,
                PremierWins = primary.PremierWins > 0 ? primary.PremierWins : secondary.PremierWins,
                ProfileLevel = primary.ProfileLevel > 0 ? primary.ProfileLevel : secondary.ProfileLevel,
                ProfileXp = primary.ProfileXp >= 0 ? primary.ProfileXp : secondary.ProfileXp
            };
        }

        private static bool TryParseClientWelcome(ReadOnlySpan<byte> buf, uint targetAccountId32, out VacLiveStatus status)
        {
            status = default!;
            int pos = 0;
            while (TryReadTag(buf, ref pos, out int field, out int wireType))
            {
                // В CMsgClientWelcome (4004) данные MatchmakingGC2ClientHello находятся в field 6 (game_data2)
                if (field == 6 && wireType == 2)
                {
                    var sub = ReadBytes(buf, ref pos);
                    if (TryParseMatchmakingHello(sub, targetAccountId32, out var mm))
                    {
                        status = mm;
                        return true;
                    }
                }
                else
                {
                    SkipField(buf, ref pos, wireType);
                }
            }
            return false;
        }

        private static bool TryParsePlayersProfile9128(ReadOnlySpan<byte> buf, uint targetAccountId32, out VacLiveStatus status)
        {
            status = default!;
            int pos = 0;
            while (TryReadTag(buf, ref pos, out int field, out int wireType))
            {
                if (field == 2 && wireType == 2)
                {
                    var sub = ReadBytes(buf, ref pos);
                    if (TryParseMatchmakingHello(sub, targetAccountId32, out var entry))
                    {
                        status = entry;
                        return true;
                    }
                }
                else
                {
                    SkipField(buf, ref pos, wireType);
                }
            }
            return false;
        }

        private static bool TryParseMatchmakingHello(ReadOnlySpan<byte> payload, uint targetAccountId32, out VacLiveStatus status)
        {
            status = new VacLiveStatus { Success = true, AccountId32 = targetAccountId32 };
            int pos = 0;
            uint accountId = 0;
            long penaltySeconds = 0;
            int penaltyReason = 0;
            int vacBanned = 0;
            int premierRating = 0;
            int premierWins = 0;
            int profileLevel = 0;
            int profileXp = -1;

            while (TryReadTag(payload, ref pos, out int field, out int wireType))
            {
                switch (field)
                {
                    case 1 when wireType == 0:
                        accountId = (uint)ReadVarint(payload, ref pos);
                        break;
                    case 3 when wireType == 2:
                    case 20 when wireType == 2:
                        ParsePlayerRanking(ReadBytes(payload, ref pos), ref premierRating, ref premierWins);
                        break;
                    case 4 when wireType == 0:
                        penaltySeconds = (long)ReadVarint(payload, ref pos);
                        break;
                    case 5 when wireType == 0:
                        penaltyReason = (int)ReadVarint(payload, ref pos);
                        break;
                    case 6 when wireType == 0:
                        vacBanned = (int)ReadVarint(payload, ref pos);
                        break;
                    case 17 when wireType == 0:
                        profileLevel = Math.Clamp((int)ReadVarint(payload, ref pos), 0, 40);
                        break;
                    case 18 when wireType == 0:
                        long rawXp = (long)ReadVarint(payload, ref pos);
                        if (rawXp >= 327_680_000)
                            profileXp = Math.Clamp((int)(rawXp - 327_680_000), 0, 5000);
                        else if (rawXp >= 0 && rawXp <= 5000)
                            profileXp = (int)rawXp;
                        break;
                    default:
                        SkipField(payload, ref pos, wireType);
                        break;
                }
            }

            if (accountId == 0 || (targetAccountId32 != 0 && accountId != targetAccountId32))
                return false;

            bool hasPenalty = penaltySeconds > 0 || vacBanned != 0;
            DateTimeOffset? until = null;
            bool isVacLive = false;

            if (hasPenalty)
            {
                until = penaltySeconds > 0
                    ? DateTimeOffset.UtcNow.AddSeconds(penaltySeconds)
                    : DateTimeOffset.UtcNow.AddYears(10);
                isVacLive = vacBanned != 0 || penaltyReason is 10 or 14 or 20 or 21 or 22 or 23 || penaltySeconds >= 86400 * 14;
            }

            status = new VacLiveStatus
            {
                Success = true,
                AccountId32 = accountId,
                HasPenalty = hasPenalty,
                IsVacLive = isVacLive,
                PenaltyReason = penaltyReason,
                PenaltySeconds = penaltySeconds,
                CooldownUntil = until,
                PremierRating = premierRating,
                PremierWins = premierWins,
                ProfileLevel = profileLevel,
                ProfileXp = profileXp
            };
            return true;
        }

        private static void ParsePlayerRanking(ReadOnlySpan<byte> sub, ref int premierRating, ref int premierWins)
        {
            int pos = 0;
            int rankId = 0;
            int wins = 0;
            int rankTypeId = 0;

            while (TryReadTag(sub, ref pos, out int field, out int wireType))
            {
                switch (field)
                {
                    case 2 when wireType == 0:
                        rankId = (int)ReadVarint(sub, ref pos);
                        break;
                    case 3 when wireType == 0:
                        wins = (int)ReadVarint(sub, ref pos);
                        break;
                    case 6 when wireType == 0:
                        rankTypeId = (int)ReadVarint(sub, ref pos);
                        break;
                    default:
                        SkipField(sub, ref pos, wireType);
                        break;
                }
            }

            // rank_type_id == 11 — Premier режим CS2 (реальный рейтинг 1..100000, отсекает мусорные/служебные значения)
            if (rankTypeId == 11 && rankId > 0 && rankId <= 100_000)
            {
                premierRating = rankId;
                premierWins = wins;
            }
        }

        private static bool TryReadTag(ReadOnlySpan<byte> buf, ref int pos, out int field, out int wireType)
        {
            if (pos >= buf.Length)
            {
                field = 0;
                wireType = 0;
                return false;
            }
            ulong tag = ReadVarint(buf, ref pos);
            field = (int)(tag >> 3);
            wireType = (int)(tag & 0x7);
            return field > 0;
        }

        private static ulong ReadVarint(ReadOnlySpan<byte> buf, ref int pos)
        {
            ulong result = 0;
            int shift = 0;
            while (pos < buf.Length)
            {
                byte b = buf[pos++];
                result |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0)
                    break;
                shift += 7;
            }
            return result;
        }

        private static ReadOnlySpan<byte> ReadBytes(ReadOnlySpan<byte> buf, ref int pos)
        {
            int len = (int)ReadVarint(buf, ref pos);
            if (len < 0 || pos + len > buf.Length)
            {
                pos = buf.Length;
                return ReadOnlySpan<byte>.Empty;
            }
            var slice = buf.Slice(pos, len);
            pos += len;
            return slice;
        }

        private static void SkipField(ReadOnlySpan<byte> buf, ref int pos, int wireType)
        {
            switch (wireType)
            {
                case 0:
                    ReadVarint(buf, ref pos);
                    break;
                case 1:
                    pos = Math.Min(buf.Length, pos + 8);
                    break;
                case 2:
                    ReadBytes(buf, ref pos);
                    break;
                case 5:
                    pos = Math.Min(buf.Length, pos + 4);
                    break;
                default:
                    pos = buf.Length;
                    break;
            }
        }

        private static T GetVTableMethod<T>(nint instancePtr, int index) where T : Delegate
        {
            nint vtablePtr = Marshal.ReadIntPtr(instancePtr);
            nint methodPtr = Marshal.ReadIntPtr(vtablePtr, index * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer<T>(methodPtr);
        }

        private static string? ResolveSteamClientDllPath(string? steamPath)
        {
            try
            {
                using var activeKey = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
                if (activeKey?.GetValue("SteamClientDll64") is string activeDll && File.Exists(activeDll))
                    return activeDll;
            }
            catch { }

            if (!string.IsNullOrWhiteSpace(steamPath))
            {
                var candidate = Path.Combine(steamPath, "steamclient64.dll");
                if (File.Exists(candidate))
                    return candidate;
            }

            try
            {
                using var steamKey = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                if (steamKey?.GetValue("SteamPath") is string regPath)
                {
                    var candidate = Path.Combine(regPath.Replace('/', '\\'), "steamclient64.dll");
                    if (File.Exists(candidate))
                        return candidate;
                }
            }
            catch { }

            return null;
        }
    }
}
