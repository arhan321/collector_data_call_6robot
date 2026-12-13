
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
    robotIPs.Distinct().Count() != 6)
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

// ==========================================
// KONEKSI 6 ROBOT SECARA PARALEL
// ==========================================

Task<bool>[] tasks = robotIPs
    .Select((ip, i) =>
        Task.Run(() => ReadRobot(i + 1, ip)))
    .ToArray();

bool[] results = await Task.WhenAll(tasks);

// ==========================================
// SUMMARY
// ==========================================

Console.WriteLine();
Console.WriteLine("========================================");
Console.WriteLine("           SUMMARY RESULTS");
Console.WriteLine("========================================");

for (int i = 0; i < robotIPs.Length; i++)
{
    Console.WriteLine(
        $"Robot {i + 1} [{robotIPs[i]}] : " +
        $"{(results[i] ? "SUCCESS" : "FAILED")}"
    );
}

Console.WriteLine("----------------------------------------");
Console.WriteLine($"Total Success : {results.Count(ok => ok)}");
Console.WriteLine($"Total Failed  : {results.Count(ok => !ok)}");
Console.WriteLine($"Finished      : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
Console.WriteLine("========================================");

return results.All(ok => ok) ? 0 : 1;

// ==========================================
// FUNGSI MEMBACA DATA ROBOT
// ==========================================

static bool ReadRobot(int id, string ip)
{
    string label = $"Robot {id} [{ip}]";
    MotomanController? robot = null;

    try
    {
        Console.WriteLine($"{label} CONNECTING...");

        robot = MotomanController.OpenConnection(
            ip, out StatusInfo status
        );

        if (status.StatusCode != 0 || robot == null)
        {
            Console.WriteLine(
                $"{label} CONNECTION FAILED | " +
                $"Code: {status.StatusCode} | {status}"
            );

            return false;
        }

        Console.WriteLine($"{label} CONNECTED");

        // ==================================
        // READ CONTROLLER STATE
        // ==================================

        var stateStatus = robot.Status.ReadState(
            out ControllerStateData state
        );

        bool stateOk = stateStatus.StatusCode == 0;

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
        else
        {
            Console.WriteLine(
                $"{label} STATE ERROR | " +
                $"Code: {stateStatus.StatusCode} | {stateStatus}"
            );
        }

        // ==================================
        // READ POSITION PULSE
        // ==================================

        var positionStatus =
            robot.ControlGroup.ReadPositionData(
                ControlGroupId.R1,
                CoordinateType.Pulse,
                0,
                0,
                out PositionData position
            );

        bool positionOk =
            positionStatus.StatusCode == 0 &&
            position.AxisData is { Length: >= 6 };

        if (positionOk)
        {
            Console.WriteLine(
                $"{label} PULSE | " +
                FormatAxis(position.AxisData!.Take(6))
            );
        }
        else
        {
            Console.WriteLine(
                $"{label} POSITION ERROR | " +
                $"Code: {positionStatus.StatusCode} | " +
                $"{positionStatus}"
            );
        }

        // ==================================
        // READ TORQUE
        // ==================================

        var torqueStatus =
            robot.ControlGroup.ReadTorqueData(
                ControlGroupId.R1,
                out TorqueData torque
            );

        bool torqueOk =
            torqueStatus.StatusCode == 0 &&
            torque.AxisData is { Length: >= 6 };

        if (torqueOk)
        {
            Console.WriteLine(
                $"{label} TORQUE (SDK RAW) | " +
                FormatAxis(torque.AxisData!.Take(6))
            );
        }
        else
        {
            Console.WriteLine(
                $"{label} TORQUE ERROR | " +
                $"Code: {torqueStatus.StatusCode} | " +
                $"{torqueStatus}"
            );
        }

        return stateOk && positionOk && torqueOk;
    }
    catch (Exception ex)
    {
        Console.WriteLine(
            $"{label} ERROR | " +
            $"{ex.GetType().Name}: {ex.Message}"
        );

        return false;
    }
    finally
    {
        if (robot != null)
        {
            try
            {
                robot.CloseConnection();
                Console.WriteLine($"{label} DISCONNECTED");
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"{label} CLOSE ERROR | {ex.Message}"
                );
            }
        }
    }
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
