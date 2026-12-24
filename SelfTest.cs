namespace BudsSwitch;

/// <summary>
/// Checks the frame parser against frames captured from real Galaxy Buds2 Pro (run with --selftest).
/// In the state frames the PC's address ends in 11 AA and the phone's in 22 BB: the address ends and the
/// phone's two other values were replaced before publishing, and the checksums recomputed.
/// </summary>
internal static class SelfTest
{
    private const ushort PC_TAIL = 0x11AA;
    private const ushort PHONE_TAIL = 0x22BB;

    private const string STATE_PC_ONLY =
        "FC 53 90 01 45 02 05 4C 0B 00 80 02 01 00 00 00 01 1E 00 FF FF FF FF 11 AA 01 02 41 00 15 00 00 00 00 00 00 00 00 00 00 00 04 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 E3 45 18 6B DB B7 CC";
    private const string STATE_PC_OWNS_AUDIO =
        "FC 53 90 01 45 02 05 4C 0B 00 85 02 01 00 00 00 01 1E 00 FF FF FF FF 11 AA 01 02 41 00 15 00 00 00 00 00 00 00 00 00 00 00 04 00 00 00 00 00 00 00 FF FF FF FF 22 BB 02 02 41 00 15 00 00 00 00 00 33 CC 00 44 DD 00 03 00 00 00 00 00 00 00 00 A6 20 19 6B C8 DB CC";
    private const string STATE_PHONE_OWNS_AUDIO =
        "FC 53 10 01 45 02 05 4C 0B 01 87 02 02 44 DD 80 01 1E 00 FF FF FF FF 22 BB 02 02 41 00 15 00 00 00 00 00 33 CC 00 44 DD 00 04 78 0B 00 00 00 00 00 FF FF FF FF 11 AA 01 02 41 00 15 00 00 00 00 00 00 00 00 00 00 00 04 00 00 00 00 00 00 00 00 A2 22 19 6B 94 F2 CC";
    private const string STATE_FLAG_NOT_SET =
        "FC 53 50 01 45 02 05 4C 0B 00 81 01 01 00 00 00 01 1E 00 FF FF FF FF 11 AA 01 01 41 00 15 00 00 00 00 00 00 00 00 00 00 00 04 00 00 00 00 00 00 00 FF FF FF FF 22 BB 02 02 40 00 00 00 00 00 00 00 33 CC 00 44 DD 00 04 00 00 00 00 00 00 00 00 8E 23 19 6B 33 76 CC";
    private const string PROPERTIES_BATTERY_77 =
        "FC 20 D0 01 45 02 02 01 01 03 02 01 00 06 02 01 01 07 02 01 01 08 02 01 4D 09 02 01 4D 0A 02 01 FF 63 E8 CC";
    private const string PROPERTIES_TWO_DEVICES = "FC 08 10 01 45 1F 02 01 02 C5 C5 CC";

    private static int _failures;

    /// <summary>Runs every check and prints one line per check.</summary>
    /// <returns>The number of failed checks.</returns>
    public static int Run()
    {
        Check("EnableAutoSwitchFrame_Bytes_MatchCapturedPhoneFrame",
            Convert.ToHexString(Smep.EnableAutoSwitchFrame) == "FC0B00014304030400000B021EAFCC");
        Check("EnableAutoSwitchFrame_Crc_IsIntact", Smep.IsIntact(Smep.EnableAutoSwitchFrame));

        Check("TryReadHostState_PcIsOnlyDevice_FlagSetAndOwnsAudio", Host(STATE_PC_ONLY, PC_TAIL) == new HostState(2, true));
        Check("TryReadHostState_PcOwnsAudio_OwnsAudioTrue", Host(STATE_PC_OWNS_AUDIO, PC_TAIL) == new HostState(2, true));
        Check("TryReadHostState_PhoneOwnsAudioRecordsReordered_OwnsAudioFalse", Host(STATE_PHONE_OWNS_AUDIO, PC_TAIL) == new HostState(2, false));
        Check("TryReadHostState_PhoneOwnsAudio_PhoneRecordOwnsAudio", Host(STATE_PHONE_OWNS_AUDIO, PHONE_TAIL) == new HostState(2, true));
        Check("TryReadHostState_FlagNotSet_VersionOne", Host(STATE_FLAG_NOT_SET, PC_TAIL) == new HostState(1, true));
        Check("TryReadHostState_UnknownHost_ReturnsFalse", Host(STATE_PC_OWNS_AUDIO, 0x1234) is null);
        Check("TryReadHostState_PropertyFrame_ReturnsFalse", Host(PROPERTIES_BATTERY_77, PC_TAIL) is null);
        byte[] alongside = Bytes(STATE_PHONE_OWNS_AUDIO);
        int phoneRecord = alongside[23] == PHONE_TAIL >> 8 ? 19 : 49;
        alongside[phoneRecord + 19] = 0x34;
        alongside[phoneRecord + 20] = 0x12;
        Check("TryReadHostState_DeviceAlongsideHasAccount_ReportsItAndNoneForThisPc",
            Smep.TryReadHostState(alongside, PC_TAIL, out HostState beside) && beside is { Account: 0, OtherAccount: 0x1234 });
        Check("TryReadHostState_ThisPcHasAccount_ReportsItAsItsOwn",
            Smep.TryReadHostState(alongside, PHONE_TAIL, out HostState own) && own is { Account: 0x1234, OtherAccount: 0 });
        Check("AccountFrame_ValueFromState_GoesOutInTheOrderTheEarbudsStoreIt",
            Smep.AccountFrame(0x1234).AsSpan().SequenceEqual(Smep.Frame(0x43, [0x04, 0x03, 0x07, 0x00, 0x00, 0x0B, 0x02, 0x01, 0x12, 0x34])));
        Check("TryReadHostState_PhoneAlongside_ReportsTheIdItsRecordCarries", beside.OwnerId == 0xCC33 && own.OwnerId == 0);
        alongside[phoneRecord + 19] = alongside[phoneRecord + 20] = 0;
        Check("TryReadHostState_RecordWithoutAccount_GivesNoId",
            Smep.TryReadHostState(alongside, PC_TAIL, out HostState bare) && bare is { OtherAccount: 0, OwnerId: 0 });

        // The shape of the advertisement heard on 12-11: only the bytes that are read, and the sample phone's id.
        byte[] advert = Convert.FromHexString("4209" + "00000000000000000000000000" + "3C" + "33CC" + "000000000000");
        Check("Read_AdvertOfEarbudsFreshOutOfTheCase_GivesOwnerAndInvites", Nearby.Read(advert) == (0xCC33, true));
        advert[15] = 0xBC;
        Check("Read_AdvertOfEarbudsInUse_DoesNotInvite", Nearby.Read(advert) == (0xCC33, false));
        Check("Read_ShorterData_IsNotTheAdvert", Nearby.Read(advert.AsSpan(0, 23)) is null);
        advert[0] = 0x02;
        Check("Read_AnotherSamsungAdvert_IsNotTheAdvert", Nearby.Read(advert) is null);

        // Advertisements of real AirPods as others captured and published them (the tests of CAPod); none was heard here.
        static AirPodsAdvert? Pods(string hex) => AirPodsAdvert.Read(Convert.FromHexString(hex.Replace(" ", "").PadRight(AirPodsAdvert.LENGTH * 2, '0')));
        Check("Read_AirPodsInTheOpenCase_GivesLevelsChargingAndLid",
            Pods("07 19 01 36 20 15 99 F9 51 00 04 FB 0F 0C 65 33 51 1A CE 8F 04 32 66 9B D1 BD 4E") is
            { Model: 0x2036, Left: 90, Right: 90, Case: 90, ChargingLeft: true, ChargingRight: true, ChargingCase: true,
              InCaseLeft: true, InCaseRight: true, InEarLeft: false, InEarRight: false, LidOpen: true, Connection: 4, OnePiece: false });
        Check("Read_AirPodsInTheClosedCase_SaysTheLidIsClosed", Pods("07 19 01 36 20 15 99 F9 59 00 04") is { LidOpen: false });
        Check("Read_RightEarbudSpeaksAndLeftIsUnknown_KeepsTheSidesApart",
            Pods("07 19 01 0E 20 0B F9 8F 03 00 05 5B 59 67 4C F7 F3 EF 01 BA F4 92 1B 26 E4 90 40") is
            { Model: 0x200E, Left: null, Right: 90, Case: null, ChargingLeft: false, ChargingRight: false, ChargingCase: false,
              InEarLeft: true, InEarRight: true, InCaseLeft: false, InCaseRight: false, LidOpen: null, Connection: 5 });
        Check("Read_OneInTheEarAndOneInTheCase_TellsWhichIsWhere",
            Pods("07 19 01 0E 20 53 66 96 53 00 05") is
            { Left: 60, Right: 60, Case: 60, ChargingLeft: false, ChargingRight: true, InEarLeft: true, InEarRight: false,
              InCaseLeft: false, InCaseRight: true, LidOpen: true });
        Check("Read_RightEarbudInTheCaseSpeaks_GivesItsLevelToTheRight",
            Pods("07 19 01 0E 20 51 9A 98 33 00 04 0C 14 E0 EB 43 3F 4B 22 C0 A9 ED CB 33 E7 09 71") is
            { Left: 90, Right: 100, Case: 80, ChargingRight: true, ChargingLeft: false, InCaseRight: true, InCaseLeft: false, InEarLeft: false });
        // From here on the bytes were written for the check, after the same layout.
        Check("Read_LeftEarbudSpeaks_GivesTheLowHalfToTheLeft", Pods("07 19 01 0E 20 2B 59 80 03 00 05") is { Left: 90, Right: 50, InEarLeft: true, InEarRight: true });
        Check("Read_FrameAirPodsSendWhileConnecting_IsNotAStatus",
            Pods("07 19 07 19 20 35 DF DE 46 76 CE 66 5C F4 6E BA B6 AC 1B 69 4C A7 D8 09 BF 9A 04") is null);
        Check("Read_AnotherAppleAdvertOrShorterData_IsNotAirPods",
            Pods("10 19 01 0E 20 0B F9 8F 03 00 05") is null && AirPodsAdvert.Read(Convert.FromHexString("0719010E200BF98F030005")) is null);
        Check("Read_HeadsetInOnePiece_IsKnownAsOne", Pods("07 19 01 0A 20 23 05 80 03 0F 04") is { OnePiece: true } && Pods("07 19 01 09 30 01 05 80 03 00 04") is { OnePiece: true });

        BudsStatus heard = Pods("07 19 01 0E 20 53 66 96 53 00 05")!.Value.ToStatus("x");
        Check("ToStatus_OneInTheEarAndOneCharging_IsWhatThePanelDraws",
            heard is { BatteryLeft: 60, BatteryRight: 60, PlaceLeft: BudsProperties.PLACE_IN_EAR, PlaceRight: BudsProperties.PLACE_IN_OPEN_CASE, Noise: null, OwnsAudio: null,
                Settings: { Heard: true, CaseBattery: 60, ChargingRight: true, ChargingLeft: false, Confirmed: null } });
        Check("ToStatus_ClosedCase_PutsBothInTheClosedCase",
            Pods("07 19 01 36 20 15 99 F9 59 00 04")!.Value.ToStatus("x") is { PlaceLeft: BudsProperties.PLACE_IN_CASE, PlaceRight: BudsProperties.PLACE_IN_CASE });
        Check("ToStatus_HeadsetInOnePiece_ShowsItsOneLevelTwiceAndNoCase",
            Pods("07 19 01 0A 20 23 05 80 03 0F 04")!.Value.ToStatus("x") is { BatteryLeft: 50, BatteryRight: 50, Settings.CaseBattery: null });
        Check("Rows_EarbudsThatAreOnlyHeard_OfferNoNoiseRow",
            !Program.Rows(heard, autostart: false).Any(row => row.Action is PanelAction.Noise or PanelAction.OpenPage));

        // The names Windows gave the services of the Galaxy Buds paired here on 12-15, with Apple's numbers in their place and a made-up address.
        Check("ReadKey_ServiceOfAnAppleHeadset_GivesAddressAndProduct",
            PodsEar.ReadKey("{0000110b-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&200e", "7&1fe5dbbf&0&A1B2C3D4E5F6_C00000000") == (0xA1B2C3D4E5F6, 0x200E));
        Check("ReadKey_ServiceOfAnotherMaker_IsNotApple",
            PodsEar.ReadKey("{0000110b-0000-1000-8000-00805f9b34fb}_VID&00010075_PID&a013", "7&1fe5dbbf&0&A1B2C3D4E5F6_C00000000") is null
            && PodsEar.ReadKey("{00001101-0000-1000-8000-00805f9b34fb}_LOCALMFG&0000", "7&3682a0b5&0&A1B2C3D4E5F6_00000006") is null);
        // A phone or a computer of Apple's is paired with a PC as well; its product number is not one of the headsets'.
        Check("ReadKey_AppleDeviceThatIsNoHeadset_IsLeftAlone",
            PodsEar.ReadKey("{0000111f-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&7306", "7&1fe5dbbf&0&A1B2C3D4E5F6_C00000000") is null);

        // What a headset that is away is taken to say: in an ear, lid open, connected to nothing, close.
        Check("Said_WornFreeAndClose_SaysAllThree",
            PodsEar.Said(Pods("07 19 01 0E 20 0B 87 8F 03 00 00")!.Value, -50) == (PodsEar.AWAY | PodsEar.IN_EAR | PodsEar.FREE | PodsEar.NEAR));
        Check("Said_PlayingOnAnotherDeviceOrIdleThere_IsNotFree",
            (PodsEar.Said(Pods("07 19 01 0E 20 0B 87 8F 03 00 05")!.Value, -50) & PodsEar.FREE) == 0 && (PodsEar.Said(Pods("07 19 01 0E 20 0B 87 8F 03 00 04")!.Value, -50) & PodsEar.FREE) == 0);
        Check("Said_IdleOnAnotherDevice_SaysSoAndNothingForAnUnknownState",
            (PodsEar.Said(Pods("07 19 01 0E 20 0B 87 8F 03 00 04")!.Value, -50) & PodsEar.IDLE) != 0
            && (PodsEar.Said(Pods("07 19 01 0E 20 0B 87 8F 03 00 09")!.Value, -50) & (PodsEar.IDLE | PodsEar.FREE)) == 0);
        Check("Said_InTheOpenCaseFarAway_SaysLidOpenOnly",
            PodsEar.Said(Pods("07 19 01 0E 20 15 87 F6 51 00 00")!.Value, -75) == (PodsEar.AWAY | PodsEar.LID_OPEN | PodsEar.FREE)
            && PodsEar.Said(Pods("07 19 01 0E 20 15 87 F6 59 00 00")!.Value, -75) == (PodsEar.AWAY | PodsEar.FREE));
        Check("Rows_AppleHeadsetPaired_OffersTheSwitchForWearing",
            Program.Rows(null, autostart: false, podsAuto: true).Single(row => row.Action == PanelAction.PodsAuto).On == true
            && Program.Rows(null, autostart: false).All(row => row.Action != PanelAction.PodsAuto));

#if WINDOWS
        // Whatever is paired with this computer: the look through Windows' registry must come back, with products that are numbers.
        // On Linux and macOS the same look would start the system's Bluetooth, which a self-test leaves alone.
        Check("Paired_OnThisComputer_ComesBackWithProductNumbers", PodsEar.Paired().Values.All(product => product != 0));
#endif
        // The form BlueZ's documentation gives, with Apple's numbers and then Samsung's in it.
        Check("ReadModalias_AppleHeadset_GivesItsProduct",
            PodsEar.ReadModalias("bluetooth:v004Cp200Ed0C68") == 0x200E && PodsEar.ReadModalias("bluetooth:v004cp2014de38a") == 0x2014);
        Check("ReadModalias_AnotherMakerAnApplePhoneOrAUsbNumber_IsNoAppleHeadset",
            PodsEar.ReadModalias("bluetooth:v0075pA013d0001") is null && PodsEar.ReadModalias("bluetooth:v004Cp7306d1000") is null
            && PodsEar.ReadModalias("usb:v05ACp200Ed0100") is null && PodsEar.ReadModalias("") is null && PodsEar.ReadModalias("bluetooth:v004Cp20") is null);
        CheckHeadsetChannel();

        var ear = new PodsEar(0);
        ear.Expect(0x200E);
        AirPodsAdvert mine = Pods("07 19 01 0E 20 0B 99 8F 03 00 05")!.Value, another = Pods("07 19 01 0E 20 0B 33 8F 03 00 05")!.Value;
        Check("Accept_AnotherModelOrTooFar_IsNotHeard",
            !ear.Accept(Pods("07 19 01 36 20 0B 99 8F 03 00 05")!.Value, 1, -40) && !ear.Accept(mine, 1, -90) && ear.Close() is null);
        Check("Accept_QuieterSecondSender_DoesNotTakeOver", ear.Accept(mine, 1, -50) && !ear.Accept(another, 2, -55) && ear.Close() == mine);
        ear.Expect(0x200E);
        Check("Accept_LouderSecondSender_IsTheOneBelieved", ear.Accept(another, 2, -60) && !ear.Accept(mine, 1, -45) && !ear.Accept(another, 2, -58) && ear.Close() == mine);
        Check("Accept_SameSenderAgain_BringsItsNewerWord", !ear.Accept(another, 1, -70) && ear.Close() == another);
        ear.Expect(0x200E);
        Check("Close_StretchInWhichNothingFit_GivesNothing", ear.Close() is null);

        var nearby = new Nearby(0);
        Check("IsNews_FirstInvitation_IsNews", nearby.IsNews(true, 100_000));
        Check("IsNews_SameAppearanceGoesOn_IsNotNews", !nearby.IsNews(true, 105_000) && !nearby.IsNews(true, 120_000));
        Check("IsNews_InUseThenInvitingAgain_IsNews", !nearby.IsNews(false, 125_000) && nearby.IsNews(true, 126_000));
        Check("IsNews_InvitingAfterSilence_IsNews", !nearby.IsNews(true, 130_000) && nearby.IsNews(true, 160_000));
        // No owner: nothing starts listening, the earbuds only count as having just left this PC.
        nearby.Listen(0, afterDisconnect: true);
        long left = Environment.TickCount64;
        Check("IsNews_StillInvitingRightAfterLeavingThisPc_IsNotNews", !nearby.IsNews(true, left + 1_000));
        // On 12-11 the first advertisement came 23 seconds after a lid that stayed closed for 24.
        Check("IsNews_BackAfterTheCaseWasClosed_IsNews", nearby.IsNews(true, left + 24_000));

        var properties = new BudsProperties();
        Check("ReadProperties_BatteryFrame_ReadsBothSides",
            Smep.ReadProperties(Bytes(PROPERTIES_BATTERY_77), properties) && properties is { BatteryLeft: 77, BatteryRight: 77, ConnectedDevices: null });
        Check("ReadProperties_SameFrameAgain_ReportsNoChange", !Smep.ReadProperties(Bytes(PROPERTIES_BATTERY_77), properties));
        Check("ReadProperties_DeviceCountFrame_ReadsCount",
            Smep.ReadProperties(Bytes(PROPERTIES_TWO_DEVICES), properties) && properties.ConnectedDevices == 2);
        var worn = new BudsProperties();
        worn.Set(0x0208, 60);
        Check("Set_BatteryZero_MeansEarbudNotThere", worn.Set(0x0208, 0) && worn.BatteryLeft is null && !worn.Set(0x0209, 0) && worn.BatteryRight is null);
        Check("Set_BatteryAbove100_IsIgnored", !worn.Set(0x0209, 0xFF) && worn.BatteryRight is null);
        Check("ReadProperties_StateFrame_IsIgnored",
            !Smep.ReadProperties(Bytes(STATE_PHONE_OWNS_AUDIO), properties) && properties is { BatteryLeft: 77, ConnectedDevices: 2 });

        Check("Frame_AutoSwitchMessage_MatchesCapturedPhoneFrame",
            Smep.Frame(0x43, [0x04, 0x03, 0x04, 0x00, 0x00, 0x0B, 0x02]).AsSpan().SequenceEqual(Smep.EnableAutoSwitchFrame));
        Check("ReadStatesFrame_Bytes_AreAReadOfProperty0200",
            Convert.ToHexString(Smep.ReadStatesFrame) == "FC0600014400029B97CC" && Smep.IsIntact(Smep.ReadStatesFrame));
        // An answer as GalaxyBudsClient decodes it: the id that was asked for, then the properties. Not captured from earbuds.
        var answered = new BudsProperties();
        byte[] answer = Smep.Frame(0x44, [0x00, 0x02, 0x08, 0x02, 0x01, 60, 0x24, 0x02, 0x04, 1, 2, 3, 4, 0x09, 0x02, 0x01, 55]);
        Check("ReadProperties_AnswerToRead_SkipsTheAskedIdAndLongValues",
            Smep.ReadProperties(answer, answered) && answered is { BatteryLeft: 60, BatteryRight: 55 });
        Check("Describe_AnswerToRead_GivesLongValuesAsLengthOnly", Smep.Describe(answer).EndsWith(": 0208=60 0224:4 0209=55"));
        // A piece of a split message, as its length bytes would mark it. Not captured from earbuds.
        byte[] piece = Smep.Frame(0x45, [0x08, 0x02, 0x01, 5]);
        piece[2] |= 0x20;
        Check("ReadProperties_PieceOfASplitMessage_IsNotRead",
            Smep.IsIntact(piece) && !Smep.ReadProperties(piece, answered) && answered.BatteryLeft == 60 && Smep.Describe(piece).EndsWith("fragment:"));
        Check("Describe_CapturedBatteryFrame_ListsEveryProperty",
            Smep.Describe(Bytes(PROPERTIES_BATTERY_77)).EndsWith(": 0202=1 0203=0 0206=1 0207=1 0208=77 0209=77 020A=255"));

        // Lines of this PC's log from 12-09: the earbuds went into the case and came out twice, the app
        // was restarted twice in between, and the audio went to the phone and came back.
        string[] log =
        [
            "12-09 17:02:09 MyBuds®: battery left 90, right 86",
            "12-09 17:02:12 MyBuds®: channel closed by earbuds",
            "12-09 17:02:12 link type 1 down: MyBuds®",
            "12-09 17:02:22 link type 1 up: MyBuds®",
            "12-09 17:02:23 DIAG link type 3 down: device ending in 0000",
            "12-09 17:02:24 MyBuds®: channel open",
            "12-09 17:02:27 MyBuds®: audio owner: this PC",
            "12-09 17:02:37 DIAG link type 3 up: device ending in 0000",
            "12-09 17:03:35 started, version 0.4.0.0, pid 37120",
            "12-09 17:03:37 MyBuds®: channel open",
            "12-09 17:03:41 MyBuds®: auto-switch flag written (was: unknown)",
            "12-09 17:03:41 MyBuds®: audio owner: this PC",
            "12-09 17:05:21 MyBuds®: channel closed by earbuds",
            "12-09 17:05:21 link type 1 down: MyBuds®",
            "12-09 17:05:25 link type 1 up: MyBuds®",
            "12-09 17:05:27 MyBuds®: channel open",
            "12-09 17:05:30 MyBuds®: audio owner: this PC",
            "12-09 17:13:30 MyBuds®: audio owner: other device",
            "12-09 17:17:45 started, version 0.4.0.0, pid 20752",
            "12-09 17:17:45 MyBuds®: channel open",
            "12-09 17:17:49 MyBuds®: audio owner: other device",
            "12-09 17:20:36 DIAG type 45, 36 bytes: 0206=2",
            "12-09 17:28:18 MyBuds®: audio owner: this PC",
        ];
        List<HistoryRow> events = HistoryWindow.Events(log);
        Check("Events_CaseInAndOutTwice_AreTwoShortDropsWithTheirLength",
            events.Where(row => row.Kind == HistoryKind.Dropped).Select(row => (row.Time, row.Text)).SequenceEqual(
                [("17:05:21", Texts.Dropped(4)), ("17:02:12", Texts.Dropped(10))]));
        Check("Events_AppRestarts_AreNeitherConnectionsNorSwitches",
            events.Select(row => row.Kind).SequenceEqual(
                [HistoryKind.Day, HistoryKind.AudioHere, HistoryKind.AudioAway, HistoryKind.Dropped, HistoryKind.Dropped]));
        Check("Events_LongerGap_IsADisconnectionAndAConnection",
            HistoryWindow.Events(["12-09 15:15:40 link type 1 down: MyBuds®", "12-09 15:54:00 link type 1 up: MyBuds®"]).Select(row => row.Kind).SequenceEqual(
                [HistoryKind.Day, HistoryKind.Connected, HistoryKind.Disconnected]));
        Check("Events_UpWithoutDown_IsAConnection", HistoryWindow.Events(["12-09 15:54:00 link type 1 up: MyBuds®"]) is [_, { Kind: HistoryKind.Connected }]);
        // 12-10: the earbuds would not connect until Bluetooth was switched off and on; Windows reported no link for it.
        Check("Events_ChannelOpensAfterRadioCameBack_IsAConnection",
            HistoryWindow.Events(
            [
                "12-10 09:40:58 started, version 0.5.0.0, pid 39028",
                "12-10 09:55:24 radio closed: radio removed",
                "12-10 09:55:25 Bluetooth radio arrived",
                "12-10 09:55:29 MyBuds®: channel open",
                "12-10 09:55:32 MyBuds®: audio owner: other device",
                "12-10 09:57:17 MyBuds®: audio owner: this PC",
            ]) is [_, { Kind: HistoryKind.AudioHere }, { Kind: HistoryKind.Connected, Time: "09:55:29" }]);
        Check("Events_RadioGoesAwayWhileConnected_IsADropWhenTheChannelIsBackSoon",
            HistoryWindow.Events(
            [
                "12-10 10:00:00 link type 1 up: MyBuds®",
                "12-10 10:05:00 radio closed: radio removed",
                "12-10 10:05:12 MyBuds®: channel open",
            ]) is [_, { Kind: HistoryKind.Dropped, Time: "10:05:00" } drop, { Kind: HistoryKind.Connected }] && drop.Text == Texts.Dropped(12));
        // 12-10 10:07-10:08, as 0.5.0 writes it: one earbud out and back, both into the case, lid closed, out again.
        Check("Events_BothEarbudsInTheCaseThenLinkDown_IsPutAwayNotADrop",
            HistoryWindow.Events(
            [
                "12-10 10:03:29 link type 1 up: MyBuds®",
                "12-10 10:07:11 MyBuds®: left out, right in ear",
                "12-10 10:07:30 MyBuds®: left in ear, right in ear",
                "12-10 10:08:05 MyBuds®: left out, right in case",
                "12-10 10:08:05 MyBuds®: left in case, right in case",
                "12-10 10:08:06 link type 1 down: MyBuds®",
                "12-10 10:08:26 link type 1 up: MyBuds®",
            ]).Select(row => row.Kind).SequenceEqual([HistoryKind.Day, HistoryKind.Connected, HistoryKind.PutAway, HistoryKind.Connected]));
        // The same minute as the log of that morning has it, copied from this PC's log.
        Check("Events_FrameDumpSaysBothInTheCase_IsPutAwayToo",
            HistoryWindow.Events(
            [
                "12-10 10:08:05 DIAG type 45, 36 bytes: 0202=1 0203=0 0206=2 0207=4 0208=76 0209=73 020A=255",
                "12-10 10:08:05 DIAG type 45, 36 bytes: 0202=1 0203=0 0206=4 0207=4 0208=76 0209=73 020A=255",
                "12-10 10:08:06 MyBuds®: channel closed by earbuds",
                "12-10 10:08:06 link type 1 down: MyBuds®",
                "12-10 10:08:26 link type 1 up: MyBuds®",
            ]).Select(row => row.Kind).SequenceEqual([HistoryKind.Day, HistoryKind.Connected, HistoryKind.PutAway]));
        string[] putAway =
        [
            "12-10 12:30:05 MyBuds®: left in case, right in case",
            "12-10 12:30:06 MyBuds®: channel closed by earbuds",
            "12-10 12:30:06 link type 1 down: MyBuds®",
            "12-10 12:30:26 link type 1 up: MyBuds®",
        ];
        Check("Events_SettingsChannelLinesBetween_ChangeNothing",
            HistoryWindow.Events(
            [
                "12-10 12:08:03 MyBuds®: settings channel open",
                putAway[0],
                "12-10 12:30:06 MyBuds®: settings channel closed",
                .. putAway[1..],
                "12-10 12:30:31 MyBuds®: settings channel did not open, error 10048",
                "12-10 12:30:32 MyBuds®: case battery 80",
            ]).Select(row => row.Kind).SequenceEqual(HistoryWindow.Events(putAway).Select(row => row.Kind))
            && HistoryWindow.Events(putAway).Any(row => row.Kind == HistoryKind.PutAway));
        Check("Events_OneInTheOpenCaseOneInTheClosed_IsPutAway",
            HistoryWindow.Events(
            [
                "12-10 12:30:05 MyBuds®: left in open case, right in case",
                .. putAway[1..],
            ]).Any(row => row.Kind == HistoryKind.PutAway));
        // 12-10 10:58 on this PC, 20 of the first line in one second: the history told each as a lost connection.
        Check("Events_CallAudioLinkDownAndUp_IsNoEvent",
            HistoryWindow.Events(
            [
                "12-10 10:58:33 link type 2 down: MyBuds®",
                "12-10 10:58:33 link type 2 down: MyBuds®",
                "12-10 10:58:41 link type 2 up: MyBuds®",
            ]).All(row => row.Kind == HistoryKind.Day));
        Check("Events_OneEarbudInTheCaseThenLinkDown_IsStillADrop",
            HistoryWindow.Events(
            [
                "12-10 10:08:05 MyBuds®: left in ear, right in case",
                "12-10 10:08:06 link type 1 down: MyBuds®",
                "12-10 10:08:26 link type 1 up: MyBuds®",
            ]) is [_, { Kind: HistoryKind.Dropped }]);

        // The values of 12-10: worn with ambient sound on, then one earbud taken out (the earbuds switch ambient off).
        worn = new BudsProperties();
        Smep.ReadProperties(Bytes(PROPERTIES_BATTERY_77), worn);
        Check("ReadProperties_CapturedFrame_SaysBothEarbudsAreWorn", worn is { PlaceLeft: BudsProperties.PLACE_IN_EAR, PlaceRight: BudsProperties.PLACE_IN_EAR, Noise: null });
        Check("Set_AmbientOn_IsAmbient", Smep.ReadProperties(Smep.Frame(0x45, [0x0C, 0x02, 0x01, 0, 0x0D, 0x02, 0x01, 1]), worn) && worn.Noise == NoiseControl.Ambient);
        Check("Set_AmbientOff_IsOff", Smep.ReadProperties(Smep.Frame(0x45, [0x0C, 0x02, 0x01, 0, 0x0D, 0x02, 0x01, 0]), worn) && worn.Noise == NoiseControl.Off);
        Check("Pack_ThenUnpack_GivesTheWindowTheSameValues",
            BudsWatcher.Unpack("x", BudsWatcher.Pack(worn, true, 3)) == new BudsStatus("x", 77, 77, true, 1, 1, NoiseControl.Off)
            && BudsWatcher.Unpack("x", BudsWatcher.Pack(new BudsProperties(), null, 0)) == new BudsStatus("x", null, null, null));
        // The bytes were worked out apart from this code (frame layout by hand, checksum by a script).
        Check("Frame_NoiseControlEachMode_IsTheExpectedBytes",
            Convert.ToHexString(NoiseFrame(NoiseControl.Off)) == "FD04007800F081DD"
            && Convert.ToHexString(NoiseFrame(NoiseControl.NoiseCancelling)) == "FD04007801D191DD"
            && Convert.ToHexString(NoiseFrame(NoiseControl.Ambient)) == "FD04007802B2A1DD");
        // Revision, ear type, left, right, coupled, main, places, case; the short message has no ear type and ends with who is charging.
        byte[] extended = [11, 0, 64, 60, 1, 0, 0x13, 85, 0xAB];
        var mixed = new List<byte>([.. NoiseFrame(NoiseControl.Off), .. SettingsChannel.Frame(97, extended), .. SettingsChannel.Frame(96, [11, 64, 60, 1, 0, 0x31, 101, 0])]);
        List<byte[]> settings = Smep.TakeFrames(mixed, SettingsChannel.FRAME_START, SettingsChannel.FRAME_END);
        Check("TakeFrames_SettingsMarkers_ReturnsEveryFrame", settings.Count == 3 && mixed.Count == 0
            && SettingsChannel.Message(settings[1]) == 97 && SettingsChannel.Payload(settings[1]).SequenceEqual(extended));
        var nothing = new BudsSettings();
        BudsSettings docked = SettingsChannel.Read(nothing, 97, extended);
        Check("Read_ExtendedStatus_KeepsItsBytesAndTheCase", docked.Extended!.SequenceEqual(extended) && docked.CaseBattery == 85);
        Check("Read_SameExtendedStatusAgain_IsNoChange", SettingsChannel.Read(docked, 97, extended) == docked);
        // What the earbuds really sent on 12-10 12:20:27, the right one in the open case and the case on its cable.
        Check("Read_RightEarbudInTheCaseOnItsCable_SaysWhoCharges",
            SettingsChannel.Read(nothing, 96, [11, 27, 24, 1, 0, 0x13, 2, 0x05]) is { CaseBattery: 2, ChargingLeft: false, ChargingRight: true, ChargingCase: true });
        // And at 12:20:55, both in the open case.
        Check("Read_BothInTheCase_BothCharge",
            SettingsChannel.Read(nothing, 96, [11, 27, 24, 1, 0, 0x33, 2, 0x15]) is { ChargingLeft: true, ChargingRight: true, ChargingCase: true });
        // Worn, they sent the case's last level in this message and 0 in the long one.
        Check("Read_BothWorn_ForgetsTheCase", SettingsChannel.Read(docked, 96, [11, 61, 57, 1, 0, 0x11, 1, 0]).CaseBattery is null);
        Check("Read_CaseLevelNotAPercentage_KeepsTheLastOne",
            SettingsChannel.Read(docked, 96, [11, 64, 60, 1, 0, 0x31, 101, 0]).CaseBattery == 85 && SettingsChannel.Read(nothing, 96, [11, 64, 60, 1, 0, 0x31, 101, 0]).CaseBattery is null);
        Check("Read_OtherMessage_IsNoChange", SettingsChannel.Read(docked, 120, extended) == docked);
        (float X, float Width)[] places = [(10, 40), (50, 60), (110, 80)];
        Check("ChoiceAt_EachValueAndBesideThem_IsItsIndexOrNone",
            Panel.ChoiceAt(places, 10) == 0 && Panel.ChoiceAt(places, 49.9f) == 0 && Panel.ChoiceAt(places, 50) == 1 && Panel.ChoiceAt(places, 189) == 2
            && Panel.ChoiceAt(places, 9) == -1 && Panel.ChoiceAt(places, 190) == -1 && Panel.ChoiceAt(places, float.NaN) == -1);
        PanelRow[] offered = Program.Rows(Preview.SAMPLE, autostart: false), plainRows = Program.Rows(Preview.SAMPLE with { Settings = null }, autostart: false);
        Check("Rows_NoiseCanBeSet_OffersItFirstWithTheReportedMode",
            offered[0] is { Action: PanelAction.Noise, ChoicesOnly: true, Selected: (int)NoiseControl.Ambient } && offered.Length == plainRows.Length + 2
            && plainRows.All(row => row.Action != PanelAction.Noise) && Program.Rows(null, autostart: false).All(row => row.Action != PanelAction.Noise));
        Check("Rows_StatusOfAnUnknownLayout_OffersNoSettingsPage",
            offered[1] is { Action: PanelAction.OpenPage, Id: BudsSetting.PAGE_EARBUDS }
            && Program.Rows(Preview.SAMPLE with { Settings = new BudsSettings(extended) }, autostart: false).All(row => row.Action != PanelAction.OpenPage));
        PanelRow[] asking = Program.Rows(null, autostart: false, take: TakeState.Asking);
        Check("Rows_EarbudsPairedButNotHere_OfferToTakeThemFirstAndNotWhileAsking",
            Program.Rows(null, autostart: false, take: TakeState.Ready)[0] is { Action: PanelAction.Take, Enabled: true }
            && asking[0] is { Action: PanelAction.Take, Enabled: false } && asking[1].StartsGroup
            && Program.Rows(null, autostart: false, take: TakeState.NoAnswer)[0] is { Action: PanelAction.Take, Enabled: true } unanswered
            && unanswered.Label == Texts.TakeAgain
            && Program.Rows(null, autostart: false).All(row => row.Action != PanelAction.Take));

        // The long status message this PC's pair sent on 12-10 12:43:58, both in the open case and the case on its cable.
        byte[] real = Convert.FromHexString("0E0443430100330A0003BF12000047014701000003660101001000020000110201000000000000000000001500000000");
        BudsSettings set = SettingsChannel.Read(nothing, 97, real);
        Check("Read_RealExtendedStatusInTheCase_SaysWhoCharges", set is { CaseBattery: 10, ChargingLeft: true, ChargingRight: true, ChargingCase: true });
        Check("Knows_ThisModelsStatusOnly", BudsSetting.Knows(real) && !BudsSetting.Knows(extended) && !BudsSetting.Knows(null)
            && !BudsSetting.Knows([.. real[..14], 0x2C, 0x01, .. real[16..]]));
        Check("Get_RealStatus_ReadsEachValueAtItsPlace",
            Named("Equalizer").Get(real) == 3 && Named("Sound balance").Get(real) == 2 && Named("Block touches").Get(real) == 0
            && Named("Left touch and hold").Get(real) == 0 && Named("Right touch and hold").Get(real) == 1 && Named("Left switches").Get(real) == 0
            && Named("After the conversation").Get(real) == 2 && Named("In-ear detection for calls").Get(real) == 1);
        // These bytes went to the earbuds on 12-10; they answered with the same bytes, or showed the change in their next status message.
        Check("Set_SettingsTriedOnTheEarbuds_SendsTheBytesTheyTook",
            Sends(Named("Block touches").Set(real, 1)) == "144:00010101010101" && Sends(Named("Right touch and hold").Set(real, 2)) == "146:0103"
            && Sends(Named("Left touch and hold").Set(real, 1)) == "146:0202 121:010100010100"
            && Sends(Named("Customize ambient sound").Set(real, 0)) == "130:000101020000" && Sends(Named("Volume by double tap on the edge").Set(real, 0)) == "149:00");
        Check("Patch_SettingsTriedOnTheEarbuds_IsWhatTheyShowedAfterwards",
            After(real, Named("Block touches").Set(real, 1))[10] == 0x3F && After(real, Named("Right touch and hold").Set(real, 2))[11] == 0x13);
        Check("Set_EveryValueOfEverySetting_ReadsBackAsThatValue", BudsSetting.ALL.All(setting =>
            Enumerable.Range(0, setting.Values?.Invoke(real).Length ?? 2).All(value => setting.Get(After(real, setting.Set(real, value))) == value)));
        Check("Set_EverySetting_SendsOnlyWhatMayBeSent", BudsSetting.ALL.All(setting =>
            Enumerable.Range(0, setting.Values?.Invoke(real).Length ?? 2).All(value => setting.Set(real, value).All(sent => SettingsChannel.MaySend(sent.Message, sent.Payload)))));
        byte[] loud = [.. real];
        (loud[23], loud[45]) = (3, 1);
        Check("Set_ExtraHighAmbientOffAtItsOwnLevel_LowersTheLevelFirst",
            Named("Ambient sound level").Values!(loud).Length == 4 && Sends(Named("Extra high ambient sound").Set(loud, 0)) == "132:02 150:00");
        // What the earbuds showed on 12-10 13:11 after the extra high ambient sound alone was turned on, and what was left after it was turned off.
        byte[] extra = After(real, Named("Extra high ambient sound").Set(real, 1));
        Check("Set_ExtraHighAmbientOnThenOff_TakesBackWhatTheEarbudsRaisedWithIt",
            extra[29] == 1 && extra[30] == 0x44 && extra[45] == 1
            && Sends(Named("Extra high ambient sound").Set(extra, 0)) == "130:010202020000 150:00" && SettingsChannel.Read(set, 150, [1]).Extended![45] == 1);
        Check("MayRing_OnlyWhenBothEarbudsAreKnownToBeOutOfTheEars",
            BudsWatcher.MayRing(Preview.SAMPLE with { PlaceLeft = BudsProperties.PLACE_OUT, PlaceRight = BudsProperties.PLACE_IN_OPEN_CASE })
            && !BudsWatcher.MayRing(Preview.SAMPLE with { PlaceLeft = BudsProperties.PLACE_OUT }) && !BudsWatcher.MayRing(null)
            && !BudsWatcher.MayRing(Preview.SAMPLE with { PlaceLeft = null, PlaceRight = BudsProperties.PLACE_OUT }));
        Check("Read_Acknowledgement_ShowsTheSetting", SettingsChannel.Read(set, 66, [149, 0]).Extended![32] == 0 && SettingsChannel.Read(set, 66, [149, 1]) == set);
        BudsSettings ringing = SettingsChannel.Sent(set, SettingsChannel.MSG_FIND_START, []), fitting = SettingsChannel.Sent(set, SettingsChannel.MSG_FIT_TEST, [1]);
        Check("Sent_SearchSoundAndFitTest_LastUntilTheEarbudsEndThem",
            ringing.Finding && !SettingsChannel.Read(ringing, SettingsChannel.MSG_FIND_STOP, []).Finding
            && fitting.Fitting && SettingsChannel.Read(fitting, SettingsChannel.MSG_FIT_RESULT, [1, 0]) is { Fitting: false, Fit: (1, 0) });
        Check("Sent_Setting_ShowsAtOnce", SettingsChannel.Sent(set, 134, [5]).Extended![9] == 5 && SettingsChannel.Sent(nothing, 134, [5]) == nothing);
        // A reset, the pairing mode, a firmware update, the debug mode, the search sound's other start, a status message; then settings cut short.
        Check("MaySend_AnythingButAWholeSetting_IsRefused",
            new byte[] { 80, 114, 176, 32, 166, 97 }.All(message => !SettingsChannel.MaySend(message, []) && !SettingsChannel.MaySend(message, [1]))
            && !SettingsChannel.MaySend(144, [0]) && !SettingsChannel.MaySend(130, [0, 1, 1, 2]) && !SettingsChannel.MaySend(157, [])
            && SettingsChannel.MaySend(SettingsChannel.MSG_FIND_START, []) && SettingsChannel.MaySend(157, [1]) && SettingsChannel.MaySend(120, [2]));
        // The equalizer stands at 3 in the real status; its message is answered with an acknowledgement.
        BudsSetting equalizer = Named("Equalizer");
        BudsSettings asked = SettingsChannel.Sent(set, 134, [5]), stale = SettingsChannel.Read(asked, 97, real);
        Check("Read_StatusWhileASettingWaits_KeepsShowingWhatWasSent",
            equalizer.IsWaiting(asked) && stale.Extended![9] == 5 && stale.Confirmed![9] == 3 && equalizer.IsWaiting(stale) && !equalizer.IsWaiting(set));
        BudsSettings twice = SettingsChannel.Sent(asked, 134, [1]), once = SettingsChannel.Read(twice, 66, [134, 5]);
        Check("Read_FirstAnswerOfTwo_DoesNotUndoTheSecond",
            once is { Pending.Length: 1 } && once.Confirmed![9] == 5 && once.Extended![9] == 1
            && SettingsChannel.Read(once, 66, [134, 1]) is { Pending.Length: 0 } both && both.Extended![9] == 1);
        // The earbuds answered the extra high ambient sound with its own message, twice.
        BudsSettings echoed = SettingsChannel.Read(SettingsChannel.Sent(set, 150, [1]), 150, [1]);
        Check("Read_AnswerThatComesTwice_IsNoChange", echoed is { Pending.Length: 0 } && echoed.Extended![45] == 1 && SettingsChannel.Read(echoed, 150, [1]) == echoed);
        BudsSettings expired = SettingsChannel.Expired(asked);
        Check("Expired_SettingNeverAnswered_GoesBackAndSaysSoUntilTheNextWord",
            expired is { Unanswered: true, Pending.Length: 0 } && expired.Extended![9] == 3 && SettingsChannel.Expired(set) == set
            && !SettingsChannel.Sent(expired, 134, [1]).Unanswered && !SettingsChannel.Read(expired, 97, real).Unanswered);
        Check("Sent_SettingTheEarbudsNeverAnswer_CountsAsTaken", SettingsChannel.Sent(set, 146, [1, 3]) is { Pending.Length: 0 } held && held.Confirmed![11] == 0x13);

        BudsStatus onTheDesk = Preview.SAMPLE with { PlaceLeft = BudsProperties.PLACE_OUT, PlaceRight = BudsProperties.PLACE_OUT };
        PanelRow[] morePage = Program.Rows(Preview.SAMPLE, autostart: false, BudsSetting.PAGE_MORE), morePageOnTheDesk = Program.Rows(onTheDesk, autostart: false, BudsSetting.PAGE_MORE);
        Check("Rows_MorePage_OffersTheSearchSoundOnlyOffTheEarAndTheFitTestOnlyOnIt",
            !morePage.Single(row => row.Action == PanelAction.Find).Enabled && morePage.Single(row => row.Action == PanelAction.FitTest).Enabled
            && morePageOnTheDesk.Single(row => row.Action == PanelAction.Find).Enabled && !morePageOnTheDesk.Single(row => row.Action == PanelAction.FitTest).Enabled);
        PanelRow[] presets = Program.Rows(Preview.SAMPLE, autostart: false, BudsSetting.FIRST_VALUES_PAGE + Array.IndexOf(BudsSetting.ALL, equalizer));
        Check("Rows_ValuesOfASetting_MarkTheCurrentOne", presets.Length == 6 && presets.Count(row => row.Checked == true) == 1 && presets[3].Checked == true);
        // The window is drawn by this app, so a screen reader needs every one of these in the menu.
        var inMenu = new HashSet<int>();
        var actionsInMenu = new HashSet<PanelAction>();
        void Walk(PanelRow[] rows)
        {
            foreach (PanelRow row in rows)
            {
                actionsInMenu.Add(row.Action);
                if (row.Action == PanelAction.Setting) inMenu.Add(row.Id);
                else if (row.Action == PanelAction.OpenPage && row.Id >= BudsSetting.FIRST_VALUES_PAGE) inMenu.Add(row.Id - BudsSetting.FIRST_VALUES_PAGE);
                else if (row.Action == PanelAction.OpenPage) Walk(Program.Rows(Preview.SAMPLE, autostart: false, row.Id));
            }
        }
        Walk(offered);
        Check("Rows_KeyboardMenu_ReachesEverySettingTheSearchSoundAndTheFitTest",
            inMenu.Count == BudsSetting.ALL.Length && actionsInMenu.Contains(PanelAction.Find) && actionsInMenu.Contains(PanelAction.FitTest));

        List<SettingsWindow.Control>[] pages = [.. Enumerable.Range(BudsSetting.PAGE_NOISE, SettingsWindow.PAGE_COUNT).Select(page => SettingsWindow.Lay(new SettingsView(Preview.SAMPLE, page)))];
        Check("Lay_EveryPage_FitsTheWindowWithNothingOverlapping", pages.All(page =>
            page.All(at => at.X >= 0 && at.Y >= 0 && at.X + at.Width <= SettingsWindow.WIDTH && at.Y + at.Height <= SettingsWindow.HEIGHT)
            && page.All(one => page.All(other => one == other || one.X + one.Width <= other.X || other.X + other.Width <= one.X || one.Y + one.Height <= other.Y || other.Y + other.Height <= one.Y))));
        Check("Lay_EverySetting_IsOnOnePage",
            pages.SelectMany(page => page).Where(at => at.Part == SettingsWindow.Part.Setting).Select(at => at.Id).Order().SequenceEqual(Enumerable.Range(0, BudsSetting.ALL.Length)));
        Check("Lay_SettingsNotKnown_LeavesOnlyThePages",
            SettingsWindow.Lay(new SettingsView(null, BudsSetting.PAGE_SOUND)).Count == SettingsWindow.PAGE_COUNT
            && SettingsWindow.Lay(new SettingsView(Preview.SAMPLE with { Settings = new BudsSettings(extended) }, BudsSetting.PAGE_SOUND)).Count == SettingsWindow.PAGE_COUNT);
        // What the earbuds did on 12-10 13:57 with one of them taken out: the window offers what they will keep.
        BudsStatus oneOut = Preview.SAMPLE with { PlaceRight = BudsProperties.PLACE_OUT }, keeps = oneOut with { Settings = set with { Confirmed = [.. real[..28], 1, .. real[29..]] } };
        bool[] Modes(BudsStatus status) => [.. SettingsWindow.Lay(new SettingsView(status, BudsSetting.PAGE_NOISE)).Where(at => at.Part == SettingsWindow.Part.Noise).Select(at => at.Enabled)];
        Check("Lay_OneEarbudOutOfTheEar_OffersOnlyOffUnlessTheEarbudsKeepNoiseWithOne",
            Modes(oneOut).SequenceEqual([true, false, false]) && Modes(keeps).All(enabled => enabled) && Modes(Preview.SAMPLE).All(enabled => enabled)
            && Modes(Preview.SAMPLE with { PlaceRight = null }).All(enabled => enabled));
        using (var canvas = new Canvas(8, 8, 1))
        {
            var noise = new SettingsView(Preview.SAMPLE, BudsSetting.PAGE_NOISE);
            SettingsWindow.Control Found(SettingsView view, Func<SettingsWindow.Control, bool> which) => SettingsWindow.Lay(view).First(which);
            SettingsWindow.Control Of(SettingsView view, string label) => Found(view, at => at.Part == SettingsWindow.Part.Setting && BudsSetting.ALL[at.Id] == Named(label));
            Check("Asked_PageOrNoiseMode_OnlyWhenItIsAnotherOne",
                SettingsWindow.Asked(canvas, noise, pages[0][0], float.NaN) is null
                && SettingsWindow.Asked(canvas, noise, pages[0][2], float.NaN) == (PanelAction.OpenPage, 0, BudsSetting.PAGE_TOUCH)
                && SettingsWindow.Asked(canvas, noise, Found(noise, at => at is { Part: SettingsWindow.Part.Noise, Id: (int)NoiseControl.Ambient }), 0) is null
                && SettingsWindow.Asked(canvas, noise, Found(noise, at => at is { Part: SettingsWindow.Part.Noise, Id: (int)NoiseControl.Off }), 0) == (PanelAction.Noise, 0, 0));
            // In the sample the conversation is not detected, so what follows it cannot be set.
            SettingsWindow.Control level = Of(noise, "Ambient sound level"), afterTalk = Of(noise, "After the conversation");
            Check("Asked_Slider_StepsWithTheArrowKeysAndStopsAtItsEnds",
                SettingsWindow.Asked(canvas, noise, level, float.NaN, 1) == (PanelAction.Setting, 2, level.Id)
                && SettingsWindow.Asked(canvas, noise, level, float.NaN, -1) == (PanelAction.Setting, 0, level.Id)
                && SettingsWindow.Asked(canvas, noise, level, float.NaN) is null && SettingsWindow.Asked(canvas, noise, level, level.X + level.Width - 14, 0) == (PanelAction.Setting, 2, level.Id)
                && SettingsWindow.Asked(canvas, noise, level, level.X + 20) is null);
            Check("Asked_SettingThatDoesNothingNow_AsksNothing", !afterTalk.Enabled && SettingsWindow.Asked(canvas, noise, afterTalk, float.NaN) is null);
            var more = new SettingsView(Preview.SAMPLE, BudsSetting.PAGE_MORE);
            Check("Asked_SwitchSearchSoundAndFitTest_AskAsThePanelDid",
                SettingsWindow.Asked(canvas, more, Of(more, "Bixby voice wake-up"), float.NaN) is (PanelAction.Setting, 0, _)
                && SettingsWindow.Asked(canvas, more, Found(more, at => at.Part == SettingsWindow.Part.Find), float.NaN) is null
                && SettingsWindow.Asked(canvas, more, Found(more, at => at.Part == SettingsWindow.Part.Fit), float.NaN) == (PanelAction.FitTest, 0, 0)
                && SettingsWindow.Asked(canvas, more with { Status = onTheDesk }, Found(more with { Status = onTheDesk }, at => at.Part == SettingsWindow.Part.Find), float.NaN) == (PanelAction.Find, 0, 0));
        }
        Check("Set_SameValuesAgain_IsNoChange", !Smep.ReadProperties(Smep.Frame(0x45, [0x0C, 0x02, 0x01, 0, 0x0D, 0x02, 0x01, 0]), worn));
        Check("Events_EmptyLog_IsEmpty", HistoryWindow.Events([]).Count == 0);
        List<HistoryRow> full = HistoryWindow.FullLog(log);
        Check("FullLog_NewestFirst_WithoutDiagnosticLines",
            // Three diagnostic lines out, one day heading in.
            full.Count == log.Length - 2 && full[1] is { Time: "17:28:18", Text: "MyBuds®: audio owner: this PC" } && !full.Any(row => row.Text.StartsWith("DIAG")));
        Check("Day_UnreadableDate_IsShownAsItIs", Texts.Day("") == "" && Texts.Day("13-40") == "13-40");

        byte[] first = Bytes(PROPERTIES_TWO_DEVICES), second = Bytes(STATE_PC_OWNS_AUDIO);
        var buffer = new List<byte> { 0x00, 0x17 };
        buffer.AddRange(first[..5]);
        Check("TakeFrames_PartialFrame_WaitsForRest", Smep.TakeFrames(buffer).Count == 0 && buffer.Count == 5);
        buffer.AddRange(first[5..]);
        buffer.AddRange(second);
        List<byte[]> taken = Smep.TakeFrames(buffer);
        Check("TakeFrames_FrameSplitAcrossReads_ReturnsBothFrames",
            taken.Count == 2 && taken[0].AsSpan().SequenceEqual(first) && taken[1].AsSpan().SequenceEqual(second) && buffer.Count == 0);

        byte[] corrupted = Bytes(PROPERTIES_BATTERY_77);
        corrupted[24] ^= 0xFF;
        buffer.AddRange(corrupted);
        buffer.AddRange(first);
        taken = Smep.TakeFrames(buffer);
        Check("TakeFrames_CorruptedFrame_IsDroppedAndNextFrameSurvives", taken.Count == 1 && taken[0].AsSpan().SequenceEqual(first));

        CheckLayouts();
        CheckDrawing();

        Console.WriteLine(_failures == 0 ? "selftest: all checks passed" : $"selftest: {_failures} FAILED");
        return _failures;
    }

    // What an Apple headset says on its own channel, and the four messages this app sends it. The first
    // battery message is the one LibrePods' authors captured from AirPods Pro 2 (docs/AAP Definitions.md);
    // the others were written here after their notes.
    private static void CheckHeadsetChannel()
    {
        static byte[] Bytes(string hex) => Convert.FromHexString(hex.Replace(" ", ""));
        const int IN_EAR = BudsProperties.PLACE_IN_EAR, IN_CASE = BudsProperties.PLACE_IN_CASE;

        var pods = new PodsState();
        Check("Read_BatteryMessageFromAirPodsPro2_GivesEachLevel",
            pods.Read(Bytes("04 00 04 00 04 00 03 02 01 64 02 01 04 01 63 01 01 08 01 11 02 01"))
            && pods is { Left: 99, Right: 100, Case: 17, ChargingLeft: true, ChargingRight: false, ChargingCase: false });
        // The ears are told of the earbud with the microphone and of the other; the battery message named the right one first.
        Check("Read_EarsAfterBattery_PutsTheFirstOnTheSideNamedFirst",
            pods.Read(Bytes("04 00 04 00 06 00 00 02")) && pods is { PlaceRight: IN_EAR, PlaceLeft: IN_CASE });
        Check("Read_BatteryNamesTheOtherEarbudFirst_TurnsTheEarsAround",
            pods.Read(Bytes("04 00 04 00 04 00 02 04 01 63 02 01 02 01 64 02 01")) && pods is { PlaceLeft: IN_EAR, PlaceRight: IN_CASE, ChargingLeft: false, Case: 17 });
        Check("Read_EarbudThatIsAway_HasNoLevel",
            pods.Read(Bytes("04 00 04 00 04 00 02 04 01 63 02 01 02 01 00 04 01")) && pods is { Left: 99, Right: null });
        Check("Read_ListeningMode_IsTakenOnceAndAnUnknownOneLeftOut",
            pods.Read(Bytes("04 00 04 00 09 00 0D 03 00 00 00")) && pods.Noise == NoiseControl.Ambient && !pods.Read(Bytes("04 00 04 00 09 00 0D 03 00 00 00"))
            && pods.Read(Bytes("04 00 04 00 09 00 0D 04 00 00 00")) && pods.Noise == NoiseControl.Adaptive
            && !pods.Read(Bytes("04 00 04 00 09 00 0D 09 00 00 00")) && pods.Noise == NoiseControl.Adaptive);
        Check("Read_AnotherSettingAShortMessageOrAForeignPacket_ChangesNothing",
            !pods.Read(Bytes("04 00 04 00 09 00 28 01 00 00 00")) && !pods.Read(Bytes("01 00 04 00")) && !pods.Read([])
            && !pods.Read(Bytes("04 00 04 00 04 00 03 02 01")) && !pods.Read(Bytes("04 00 04 00 06 00 00")) && pods is { Left: 99, Noise: NoiseControl.Adaptive });
        Check("ToStatus_WhatTheChannelSaid_IsExactAndNotMarkedAsHeard",
            pods.ToStatus("x", 0x2014) is { Name: "x", Model: 0x2014, BatteryLeft: 99, BatteryRight: null, OwnsAudio: null, Noise: NoiseControl.Adaptive,
                Settings: { Heard: false, CaseBattery: 17, ChargingLeft: false, Extended: null } });

        var early = new PodsState();
        Check("Read_EarsBeforeAnyBattery_HaveNoSideUntilItComes",
            !early.Read(Bytes("04 00 04 00 06 00 00 02")) && early is { PlaceLeft: null, PlaceRight: null }
            && early.Read(Bytes("04 00 04 00 04 00 02 04 01 63 02 01 02 01 64 02 01")) && early is { PlaceLeft: IN_EAR, PlaceRight: IN_CASE });
        var onePiece = new PodsState();
        Check("Read_HeadsetInOnePiece_HasItsLevelAndPlaceOnBothSides",
            onePiece.Read(Bytes("04 00 04 00 04 00 01 01 01 50 02 01")) && onePiece is { Left: 80, Right: 80, Case: null }
            && onePiece.Read(Bytes("04 00 04 00 06 00 00 00")) && onePiece is { PlaceLeft: IN_EAR, PlaceRight: IN_EAR });

        Check("NoiseFrame_EachMode_IsItsMessage",
            Convert.ToHexString(Aap.NoiseFrame(NoiseControl.Off)) == "0400040009000D01000000" && Convert.ToHexString(Aap.NoiseFrame(NoiseControl.NoiseCancelling)) == "0400040009000D02000000"
            && Convert.ToHexString(Aap.NoiseFrame(NoiseControl.Ambient)) == "0400040009000D03000000" && Convert.ToHexString(Aap.NoiseFrame(NoiseControl.Adaptive)) == "0400040009000D04000000");
        Check("MaySend_TheFourMessages_AreAllowed",
            Aap.MaySend(Aap.Handshake) && Aap.MaySend(Aap.Features) && Aap.MaySend(Aap.Notifications)
            && Enum.GetValues<NoiseControl>().All(mode => Aap.MaySend(Aap.NoiseFrame(mode))));
        // A mode that does not exist, the setting that claims the connection, the request for the keys, a new name, and a mode with something after it.
        Check("MaySend_AnythingElse_IsRefused",
            !Aap.MaySend(Bytes("04 00 04 00 09 00 0D 05 00 00 00")) && !Aap.MaySend(Bytes("04 00 04 00 09 00 0D 00 00 00 00"))
            && !Aap.MaySend(Bytes("04 00 04 00 09 00 06 01 00 00 00")) && !Aap.MaySend(Bytes("04 00 04 00 30 00 05 00"))
            && !Aap.MaySend(Bytes("04 00 04 00 1A 00 01 01 00 41")) && !Aap.MaySend(Bytes("04 00 04 00 09 00 0D 01 00 00 01")) && !Aap.MaySend([]));
        // The message with the serial numbers: only its kind and length may reach the log.
        Check("Describe_AnyPacket_ShowsKindAndLengthAndOfASettingItsValue",
            Aap.Describe(Bytes("04 00 04 00 1D 00 02 D5 00 04 00 41 69 72 50 6F 64 73")) == "headset message 1D, 18 bytes"
            && Aap.Describe(Bytes("04 00 04 00 09 00 0D 02 00 00 00")) == "headset setting 0D: 02" && Aap.Describe(Bytes("01 00 04 00 00 00 01")) == "headset packet, 7 bytes");

        BudsStatus adaptive = pods.ToStatus("x", 0x2014);
        Check("Rows_AppleHeadsetOnItsChannel_OffersItsModesFirstAndTheFourthWhereTheModelHasIt",
            Program.Rows(adaptive, autostart: false)[0] is { Action: PanelAction.Noise, ChoicesOnly: true, Choices.Length: 4, Selected: (int)NoiseControl.Adaptive }
            && Program.Rows(adaptive with { Model = 0x200E, Noise = NoiseControl.Ambient }, autostart: false)[0] is { Action: PanelAction.Noise, Choices.Length: 3, Selected: (int)NoiseControl.Ambient }
            && Program.Rows(adaptive, autostart: false).All(row => row.Action != PanelAction.OpenPage));
        // AirPods without noise control never name a mode.
        Check("Rows_AppleHeadsetThatNamesNoMode_OffersNoNoiseRow",
            Program.Rows(adaptive with { Noise = null }, autostart: false).All(row => row.Action != PanelAction.Noise));
        Check("PodsNoiseNames_BothLanguages_HaveANameForEachMode",
            Texts.PodsNoiseNames(adaptive: true).Length == Enum.GetValues<NoiseControl>().Length && Texts.PodsNoiseNames(adaptive: false).Length == 3);
#if !WINDOWS
        CheckL2capAddress();
#endif
    }

#if !WINDOWS
    // The address the Linux kernel takes for an L2CAP socket (sockaddr_l2 in include/net/bluetooth/l2cap.h):
    // 14 bytes, the family, the channel's number, then the device's address with its lowest byte first.
    private static unsafe void CheckL2capAddress()
    {
        var address = new Bluez.L2capAddress(0xA1B2C3D4E5F6, Aap.PSM);
        Check("L2capAddress_ForTheKernel_HasItsLayout", sizeof(Bluez.L2capAddress) == 14
            && Convert.ToHexString(new ReadOnlySpan<byte>(&address, sizeof(Bluez.L2capAddress))) == "1F00" + "0110" + "F6E5D4C3B2A1" + "0000" + "00" + "00");
    }
#endif

    // Sizes of the 64-bit Windows structures, worked out from the SDK headers; a wrong layout would
    // make Windows reject the call or read garbage.
    private static unsafe void CheckLayouts()
    {
        Check("SOCKADDR_BTH_Size_Is30", sizeof(Native.SOCKADDR_BTH) == 30);
        Check("BLUETOOTH_DEVICE_INFO_Size_Is560", sizeof(Native.BLUETOOTH_DEVICE_INFO) == 560);
        Check("BLUETOOTH_RADIO_INFO_Size_Is520", sizeof(Native.BLUETOOTH_RADIO_INFO) == 520);
        Check("BLUETOOTH_DEVICE_SEARCH_PARAMS_Size_Is40", sizeof(Native.BLUETOOTH_DEVICE_SEARCH_PARAMS) == 40);
        Check("DEV_BROADCAST_HANDLE_Size_Is56", sizeof(Native.DEV_BROADCAST_HANDLE) == 56);
        Native.DEV_BROADCAST_HANDLE handle;
        Check("DEV_BROADCAST_HANDLE_DataOffset_Is52", (byte*)&handle.Data - (byte*)&handle == 52);
        Check("DEV_BROADCAST_DEVICEINTERFACE_Size_Is32", sizeof(Native.DEV_BROADCAST_DEVICEINTERFACE_W) == 32);
        Check("NOTIFYICONDATAW_Size_Is976", sizeof(Native.NOTIFYICONDATAW) == 976);
        Check("WNDCLASSEXW_Size_Is80", sizeof(Native.WNDCLASSEXW) == 80);
        Check("MSG_Size_Is48", sizeof(Native.MSG) == 48);
        Check("TRACKMOUSEEVENT_Size_Is24", sizeof(Native.TRACKMOUSEEVENT) == 24);
        Check("HIGHCONTRASTW_Size_Is16", sizeof(Native.HIGHCONTRASTW) == 16);
        Check("UPDATELAYEREDWINDOWINFO_Size_Is80", sizeof(Native.UPDATELAYEREDWINDOWINFO) == 80);
        Check("MONITORINFO_Size_Is40", sizeof(Native.MONITORINFO) == 40);
        Check("PAINTSTRUCT_Size_Is72", sizeof(Native.PAINTSTRUCT) == 72);
        Check("MINMAXINFO_Size_Is40", sizeof(Native.MINMAXINFO) == 40);
        Check("NOTIFYICONIDENTIFIER_Size_Is40", sizeof(Native.NOTIFYICONIDENTIFIER) == 40);
    }

    private static void CheckDrawing()
    {
        Check("Decelerate_Ends_AreZeroAndOne", Scene.Decelerate(0) < 0.001f && Scene.Decelerate(1) > 0.999f);
        // Windows' entrance curve has covered most of the way after a third of the time.
        Check("Decelerate_AfterAThird_IsMostlyThere", Scene.Decelerate(0.33f) is > 0.7f and < 0.85f);
        Check("Accelerate_AfterAThird_HasBarelyMoved", Scene.Accelerate(0.33f) is > 0f and < 0.1f);

        Check("Contrast_BlackOnWhite_Is21", Scene.Contrast(0xFF000000, 0xFFFFFFFF) is > 20.9f and < 21.1f);
        Check("Contrast_SameColor_Is1", Scene.Contrast(0xFF336699, 0xFF336699) is > 0.99f and < 1.01f);
        foreach (Look look in (Look[])[Look.Dark, Look.Light])
        {
            Palette palette = Palette.For(look);
            // Text needs 4.5 to 1, a level bar 3 to 1 (WCAG 2.2, 1.4.3 and 1.4.11); the quiet text is
            // see-through, so it is checked as the solid color it ends up as on the surface.
            Check($"Palette_{look}Text_IsReadable", Scene.Contrast(palette.Text, palette.SurfaceBottom) >= 4.5f);
            Check($"Palette_{look}SecondaryText_IsReadable", Scene.Contrast(Scene.Over(palette.Secondary, palette.SurfaceTop), palette.SurfaceTop) >= 4.5f);
            foreach (uint level in (uint[])[palette.Good, palette.Low, palette.Critical])
                Check($"Palette_{look}Level{level:X8}_StandsOut", Scene.Contrast(level, palette.SurfaceTop) >= 3);
            Check($"Readable_{look}AccentLikeSurface_StandsOut", Scene.Contrast(Scene.Readable(palette.SurfaceBottom, palette), palette.SurfaceBottom) >= 3);
            Check($"Readable_{look}StrongAccent_IsKept", Scene.Readable(palette.Good, palette) == palette.Good);
            // Windows' default blue is too dark for the dark surface and fine on the light one; it stays a blue either way.
            uint blue = Scene.Readable(0xFF0078D4, palette);
            Check($"Readable_{look}WindowsBlue_StaysBlueAndStandsOut", Scene.Contrast(blue, palette.SurfaceBottom) >= 3 && (blue & 0xFF) > ((blue >> 16) & 0xFF) + 60);
        }

        Check("Lower_BothKnown_GivesSmaller", Scene.Lower(40, 9) == 9);
        Check("Lower_OneKnown_GivesThatOne", Scene.Lower(null, 55) == 55 && Scene.Lower(55, null) == 55);
        Check("Lower_NoneKnown_IsNull", Scene.Lower(null, null) is null);
        Check("IsAway_OnlyOtherSideReports_IsTrue", Scene.IsAway(null, 80) && !Scene.IsAway(80, null) && !Scene.IsAway(80, 80));
        Check("IsAway_NeitherSideReports_IsFalse", !Scene.IsAway(null, null));

        var low = new BudsStatus("x", 80, 9, true);
        Check("CardLine_ConnectedWithLowSide_SaysSo", Texts.CardLine(CardKind.Connected, low) != Texts.Connected);
        Check("CardLine_ConnectedWithGoodLevels_IsPlain", Texts.CardLine(CardKind.Connected, low with { BatteryRight = 15 }) == Texts.Connected);
        var offer = new CardContent(CardKind.Nearby, "x", Texts.CardLine(CardKind.Nearby, low), null, null, Look.Dark, 0xFF4C8DFF);
        Check("MovingMs_NearbyCardWhileAsking_NeverRests",
            float.IsPositiveInfinity(Scene.MovingMs(offer with { Take = TakeState.Asking })) && float.IsFinite(Scene.MovingMs(offer)));
        Check("NearbyLine_EachState_SaysSomethingElse",
            new[] { TakeState.Ready, TakeState.Asking, TakeState.NoAnswer }.Select(Texts.NearbyLine).Distinct().Count() == 3 && offer.Subtitle == Texts.NearbyLine(TakeState.Ready));
        Check("Tooltip_UnknownLevels_HasNoEmptyLine", !Texts.Tooltip(new BudsStatus("x", null, null, null)).Contains("\n\n"));
        Check("Tooltip_Longest_FitsTheTrayLimit", Texts.Tooltip(new BudsStatus(new string('x', 60), 100, 100, false)).Length < 128);
    }

    private static HostState? Host(string frame, ushort tail) =>
        Smep.TryReadHostState(Bytes(frame), tail, out HostState state) ? state with { Account = 0, OtherAccount = 0, OwnerId = 0 } : null;

    private static byte[] Bytes(string hex) => Convert.FromHexString(hex.Replace(" ", ""));

    private static byte[] NoiseFrame(NoiseControl mode) => SettingsChannel.Frame(BudsSetting.SET_NOISE, [SettingsChannel.NoiseValue(mode)]);

    private static BudsSetting Named(string english) => BudsSetting.ALL.Single(setting => setting.Label.English == english);

    private static string Sends(SettingMessage[] sent) => string.Join(" ", sent.Select(message => $"{message.Message}:{Convert.ToHexString(message.Payload)}"));

    /// <summary>The long status message once the earbuds took what was sent.</summary>
    private static byte[] After(byte[] extended, SettingMessage[] sent) =>
        sent.Aggregate(extended, (status, message) => BudsSetting.Patch(status, message.Message, message.Payload));

    private static void Check(string name, bool passed)
    {
        if (!passed) _failures++;
        Console.WriteLine($"{(passed ? "ok  " : "FAIL")} {name}");
    }
}
