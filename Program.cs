using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using YMConnect;

// ==========================================
// KONFIGURASI IP 6 ROBOT YASKAWA
// ==========================================

string[] robotIPs =
{
    "10.59.113.128", // Robot 1
    "10.59.113.129", // Robot 2
    "10.59.113.130", // Robot 3
    "10.59.113.131", // Robot 4
    "10.59.113.132", // Robot 5
    "10.59.113.133"  // Robot 6
};

// ==========================================
// VALIDASI WINDOWS DAN IP
// ==========================================

if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
{
    Console.WriteLine("This test requires Windows x64.");
    return 2;
}

if (robotIPs.Length != 6 ||
    robotIPs.Any(ip =>
        !IPAddress.TryParse(ip, out var address) ||
        address.AddressFamily != AddressFamily.InterNetwork) ||
    robotIPs.Select(IPAddress.Parse).Distinct().Count() != 6)
{
    Console.WriteLine("Invalid robot IP configuration.");
    return 2;
}

Console.WriteLine("========================================");
Console.WriteLine("     RMS - YMCONNECT 6 ROBOT TEST");
Console.WriteLine("========================================");
Console.WriteLine($"Started: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
Console.WriteLine($"Total Robot: {robotIPs.Length}");
Console.WriteLine();

Stopwatch totalTimer = Stopwatch.StartNew();

// ==========================================
// KONEKSI 6 ROBOT SECARA PARALEL
// ==========================================

Task<RobotResult>[] tasks = robotIPs
    .Select((ip, i) =>
        Task.Run(() => ReadRobot(i + 1, ip)))
    .ToArray();

RobotResult[] results = await Task.WhenAll(tasks);
totalTimer.Stop();

// ==========================================
// SUMMARY
// ==========================================

Console.WriteLine();
Console.WriteLine("========================================");
Console.WriteLine("           SUMMARY RESULTS");
Console.WriteLine("========================================");

for (int i = 0; i < robotIPs.Length; i++)
{
    RobotResult result = results[i];

    Console.WriteLine(
        $"Robot {i + 1} [{robotIPs[i]}] : " +
        $"{(result.Success ? "SUCCESS" : "FAILED")}"
    );

    Console.WriteLine($"  Connection  : {result.Connection}");
    Console.WriteLine($"  State       : {result.State}");
    Console.WriteLine($"  Position    : {result.Position}");
    Console.WriteLine($"  Torque      : {result.Torque}");
    Console.WriteLine($"  Disconnect  : {result.Disconnect}");
    Console.WriteLine($"  Duration    : {result.ElapsedMilliseconds} ms");

    if (result.Errors.Count > 0)
    {
        Console.WriteLine("  Error Details:");

        foreach (string error in result.Errors)
        {
            Console.WriteLine($"    - {error}");
        }
    }

    Console.WriteLine();
}

Console.WriteLine("----------------------------------------");
Console.WriteLine($"Total Success : {results.Count(r => r.Success)}");
Console.WriteLine($"Total Failed  : {results.Count(r => !r.Success)}");
Console.WriteLine($"Connected     : {results.Count(r => r.Connection == "SUCCESS")}");
Console.WriteLine($"Connect Failed: {results.Count(r => r.Connection == "FAILED")}");
Console.WriteLine($"Data Complete : {results.Count(r => r.DataComplete)}");
Console.WriteLine($"Data Failed   : {results.Count(r => r.Connection == "SUCCESS" && !r.DataComplete)}");
Console.WriteLine($"Close Failed  : {results.Count(r => r.Disconnect == "FAILED")}");
Console.WriteLine($"Total Duration: {totalTimer.ElapsedMilliseconds} ms");
Console.WriteLine($"Finished      : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
Console.WriteLine("========================================");

return results.All(r => r.Success) ? 0 : 1;

// ==========================================
// FUNGSI MEMBACA DATA ROBOT
// ==========================================

static RobotResult ReadRobot(int id, string ip)
{
    string label = $"Robot {id} [{ip}]";
    MotomanController? robot = null;
    RobotResult result = new();
    Stopwatch robotTimer = Stopwatch.StartNew();
    string operation = "OpenConnection";

    try
    {
        Console.WriteLine($"{label} CONNECTING...");
        Stopwatch connectionTimer = Stopwatch.StartNew();

        robot = MotomanController.OpenConnection(
            ip, out StatusInfo status
        );

        connectionTimer.Stop();

        if (status.StatusCode != 0 || robot == null)
        {
            result.Connection = "FAILED";

            if (status.StatusCode != 0)
            {
                CheckStatus(label, operation, status, result,
                    connectionTimer.ElapsedMilliseconds);
            }
            else
            {
                AddError(label, result,
                    "OpenConnection FAILED | SDK code: 0 | Controller object is null.");
            }

            return result;
        }

        result.Connection = "SUCCESS";
        CheckStatus(label, operation, status, result,
            connectionTimer.ElapsedMilliseconds);

        Console.WriteLine($"{label} CONNECTED");

        // ==================================
        // READ CONTROLLER STATE
        // ==================================

        operation = "ReadState";
        Stopwatch stateTimer = Stopwatch.StartNew();

        try
        {
            var stateStatus = robot.Status.ReadState(
                out ControllerStateData state
            );

            stateTimer.Stop();

            bool stateOk = CheckStatus(label, operation, stateStatus,
                result, stateTimer.ElapsedMilliseconds);

            if (stateOk)
            {
                Console.WriteLine(
                    $"{label} STATE | " +
                    $"Running: {state.IsRunning} | " +
                    $"Servo: {state.IsServoOn} | " +
                    $"Alarm: {state.IsAlarming} | " +
                    $"Mode: {state.ControlMode}"
                );
            }

            result.State = stateOk ? "SUCCESS" : "FAILED";
        }
        catch (Exception ex)
        {
            result.State = "FAILED";
            AddException(label, operation, result, ex,
                stateTimer.ElapsedMilliseconds);
        }

        // ==================================
        // READ POSITION PULSE
        // ==================================

        operation = "ReadPositionData";
        Stopwatch positionTimer = Stopwatch.StartNew();

        try
        {
            var positionStatus =
                robot.ControlGroup.ReadPositionData(
                    ControlGroupId.R1,
                    CoordinateType.Pulse,
                    0,
                    0,
                    out PositionData position
                );

            positionTimer.Stop();

            bool positionSdkOk = CheckStatus(label, operation, positionStatus,
                result, positionTimer.ElapsedMilliseconds);

            bool positionOk = positionSdkOk &&
                position.AxisData is { Length: >= 6 };

            if (positionOk)
            {
                Console.WriteLine(
                    $"{label} PULSE | " +
                    FormatAxis(position.AxisData!.Take(6))
                );
            }
            else if (positionSdkOk)
            {
                AddError(label, result,
                    "ReadPositionData FAILED | SDK code: 0 | Invalid axis data (null or fewer than 6 values).");
            }

            result.Position = positionOk ? "SUCCESS" : "FAILED";
        }
        catch (Exception ex)
        {
            result.Position = "FAILED";
            AddException(label, operation, result, ex,
                positionTimer.ElapsedMilliseconds);
        }

        // ==================================
        // READ TORQUE
        // ==================================

        operation = "ReadTorqueData";
        Stopwatch torqueTimer = Stopwatch.StartNew();

        try
        {
            var torqueStatus =
                robot.ControlGroup.ReadTorqueData(
                    ControlGroupId.R1,
                    out TorqueData torque
                );

            torqueTimer.Stop();

            bool torqueSdkOk = CheckStatus(label, operation, torqueStatus,
                result, torqueTimer.ElapsedMilliseconds);

            bool torqueOk = torqueSdkOk &&
                torque.AxisData is { Length: >= 6 };

            if (torqueOk)
            {
                Console.WriteLine(
                    $"{label} TORQUE (SDK RAW) | " +
                    FormatAxis(torque.AxisData!.Take(6))
                );
            }
            else if (torqueSdkOk)
            {
                AddError(label, result,
                    "ReadTorqueData FAILED | SDK code: 0 | Invalid axis data (null or fewer than 6 values).");
            }

            result.Torque = torqueOk ? "SUCCESS" : "FAILED";
        }
        catch (Exception ex)
        {
            result.Torque = "FAILED";
            AddException(label, operation, result, ex,
                torqueTimer.ElapsedMilliseconds);
        }
    }
    catch (Exception ex)
    {
        if (operation == "OpenConnection")
        {
            result.Connection = "FAILED";
        }

        AddException(label, operation, result, ex,
            robotTimer.ElapsedMilliseconds);
    }
    finally
    {
        // ==================================
        // CLOSE CONNECTION
        // ==================================

        if (robot != null)
        {
            Stopwatch closeTimer = Stopwatch.StartNew();

            try
            {
                robot.CloseConnection();
                result.Disconnect = "SUCCESS";
                Console.WriteLine(
                    $"{label} DISCONNECTED | {closeTimer.ElapsedMilliseconds} ms"
                );
            }
            catch (Exception ex)
            {
                result.Disconnect = "FAILED";
                AddException(label, "CloseConnection", result, ex,
                    closeTimer.ElapsedMilliseconds);
            }
        }

        robotTimer.Stop();
        result.ElapsedMilliseconds = robotTimer.ElapsedMilliseconds;

        Console.WriteLine(
            $"{label} RESULT: {(result.Success ? "SUCCESS" : "FAILED")} | " +
            $"{result.ElapsedMilliseconds} ms"
        );
    }

    return result;
}

// ==========================================
// CEK STATUS DAN ERROR ASLI YMCONNECT
// ==========================================

static bool CheckStatus(
    string label,
    string operation,
    StatusInfo status,
    RobotResult result,
    long elapsedMilliseconds)
{
    if (status.StatusCode == 0)
    {
        Console.WriteLine(
            $"{label} {operation} SDK SUCCESS | Code: 0 | " +
            $"{elapsedMilliseconds} ms"
        );
        return true;
    }

    // Preserve the SDK status code and expose its 32-bit representation.
    uint rawCode = unchecked((uint)status.StatusCode);

    AddError(label, result,
        $"{operation} FAILED | Code: {status.StatusCode} | " +
        $"Hex: 0x{status.StatusCode:X} | Hex32: 0x{rawCode:X8} | " +
        $"Binary32: {FormatBinary32(rawCode)} | SDK: {status} | " +
        $"{elapsedMilliseconds} ms"
    );

    if (status.StatusCode == 196614)
    {
        Console.WriteLine(
            $"{label} HINT | Controller response timeout; " +
            "check actual IP, network route, controller availability, and SDK communication settings."
        );
    }

    return false;
}

// ==========================================
// CATAT ERROR DAN EXCEPTION C#
// ==========================================

static void AddError(string label, RobotResult result, string error)
{
    result.Errors.Add(error);
    Console.WriteLine($"{label} ERROR | {error}");
}

static void AddException(
    string label,
    string operation,
    RobotResult result,
    Exception ex,
    long elapsedMilliseconds)
{
    uint rawHResult = unchecked((uint)ex.HResult);

    AddError(label, result,
        $"{operation} EXCEPTION | {ex.GetType().Name}: {ex.Message} | " +
        $"HResult: 0x{ex.HResult:X8} | HResult Decimal: {ex.HResult} | " +
        $"HResult Binary32: {FormatBinary32(rawHResult)} | " +
        $"{elapsedMilliseconds} ms"
    );

    // Inspect managed exceptions and their inner exceptions for OS/socket errors.
    for (Exception? current = ex; current != null; current = current.InnerException)
    {
        if (current is SocketException socket)
        {
            uint nativeCode = unchecked((uint)socket.NativeErrorCode);
            AddError(label, result,
                $"{operation} SOCKET ERROR | SocketErrorCode: {socket.SocketErrorCode} | " +
                $"NativeErrorCode: {socket.NativeErrorCode} | " +
                $"Hex32: 0x{nativeCode:X8} | Binary32: {FormatBinary32(nativeCode)} | " +
                $"Message: {socket.Message}");
        }
        else if (current is System.ComponentModel.Win32Exception win32)
        {
            uint nativeCode = unchecked((uint)win32.NativeErrorCode);
            AddError(label, result,
                $"{operation} WIN32 ERROR | NativeErrorCode: {win32.NativeErrorCode} | " +
                $"Hex32: 0x{nativeCode:X8} | Binary32: {FormatBinary32(nativeCode)} | " +
                $"Message: {win32.Message}");
        }
    }

    // ToString includes type, message, stack trace and inner exceptions.
    Console.WriteLine($"{label} EXCEPTION DETAILS | {ex}");
}

// ==========================================
// FORMAT BINARY 32-BIT (4 GROUPS OF 8 BITS)
// ==========================================

static string FormatBinary32(uint code)
{
    string bits = Convert.ToString((long)code, 2).PadLeft(32, '0');

    return $"{bits[..8]} {bits[8..16]} {bits[16..24]} {bits[24..32]}";
}

// ==========================================
// FORMAT AXIS S, L, U, R, B, T
// ==========================================

static string FormatAxis<T>(IEnumerable<T> values)
{
    string[] axes = { "S", "L", "U", "R", "B", "T" };

    return string.Join(
        " | ",
        values.Select((value, i) => $"{axes[i]}: {value}")
    );
}

// ==========================================
// MODEL HASIL PENGUJIAN SETIAP ROBOT
// ==========================================

sealed class RobotResult
{
    public string Connection { get; set; } = "NOT RUN";
    public string State { get; set; } = "NOT RUN";
    public string Position { get; set; } = "NOT RUN";
    public string Torque { get; set; } = "NOT RUN";
    public string Disconnect { get; set; } = "NOT RUN";
    public long ElapsedMilliseconds { get; set; }
    public List<string> Errors { get; } = new();

    public bool DataComplete =>
        State == "SUCCESS" &&
        Position == "SUCCESS" &&
        Torque == "SUCCESS";

    public bool Success =>
        Connection == "SUCCESS" &&
        DataComplete &&
        Disconnect == "SUCCESS" &&
        Errors.Count == 0;
}
