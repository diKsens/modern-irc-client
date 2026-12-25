
import clr, time
clr.AddReference("System.Diagnostics.Process")
from System import Environment, PlatformID
from System.Diagnostics import Process, ProcessStartInfo

WINDOWS = Environment.OSVersion.Platform == PlatformID.Win32NT
LABELS = [("cpu", "CPU"), ("ram", "RAM"), ("gpu", "GPU"), ("os", "OS"), ("uptime", "Uptime")]
NVIDIA = ["--query-gpu=name,memory.total,utilization.gpu,temperature.gpu", "--format=csv,noheader,nounits"]

# PowerShell liefert Zeilen der Form Art|Wert|... (schnelle Werte zuerst)
POWERSHELL = {
    "os": """$o = Get-CimInstance Win32_OperatingSystem; "os|$($o.Caption)"; "uptime|$([int]((Get-Date) - $o.LastBootUpTime).TotalSeconds)" """,
    "ram": """$m = Get-CimInstance Win32_OperatingSystem; "ram|$($m.TotalVisibleMemorySize)|$($m.FreePhysicalMemory)" """,
    "cpu": """$c = @(Get-CimInstance Win32_Processor -Property Name,NumberOfCores,NumberOfLogicalProcessors)[0]; "cpu|$($c.Name)|$($c.NumberOfCores)|$($c.NumberOfLogicalProcessors)"; "load|$((Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'").PercentProcessorTime)" """,
    "gpu": """Get-CimInstance Win32_VideoController | Where-Object { $_.PNPDeviceID -like 'PCI*' } | ForEach-Object { "gpu|$($_.Name)" }
Get-ItemProperty 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}\\0*' -ErrorAction SilentlyContinue | ForEach-Object { "vram|$($_.DriverDesc)|$($_.'HardwareInformation.qwMemorySize')" }
if (Get-Command nvidia-smi -ErrorAction SilentlyContinue) { nvidia-smi NVIDIA_ARGS | ForEach-Object { "nvidia|" + ($_ -replace ', ', '|') } }""",
}


def run(program, arguments, seconds):
    """Startet ein Programm und gibt zurueck, was es bis zum Ende der Frist ausgegeben hat."""
    info = ProcessStartInfo(program)
    for argument in arguments:
        info.ArgumentList.Add(argument)
    info.UseShellExecute = False
    info.CreateNoWindow = True
    info.RedirectStandardOutput = True
    info.RedirectStandardError = True
    try:
        process = Process.Start(info)
        output = process.StandardOutput.ReadToEndAsync()
        errors = process.StandardError.ReadToEndAsync()
        if not process.WaitForExit(int(seconds * 1000)):
            process.Kill(True)
        return output.Result if output.Wait(300) else ""
    except Exception:
        return ""  # Programm nicht vorhanden


def read(path):
    try:
        with open(path) as f:
            return f.read()
    except Exception:
        return ""


def find(pattern):
    import glob
    return sorted(glob.glob(pattern))


def number(text):
    try:
        return float(text)
    except ValueError:
        return None


def decimal(value):
    text = "%.1f" % value
    if text.endswith(".0"):
        text = text[:-2]
    return text.replace(".", DECIMAL)


def short(name):
    import re
    name = re.sub(r"\((R|TM|tm)\)", "", name)
    name = re.sub(r"\s+(CPU\s+)?@.*$|\s+\d+-Core Processor|\s+with Radeon.*$", "", name)
    name = re.sub(r"^(Intel Core|Intel|AMD|NVIDIA GeForce|NVIDIA)\s+|^Microsoft\s+", "", name.strip())
    return " ".join(name.split())


def details(name, parts):
    parts = [p for p in parts if p]
    return "%s (%s)" % (name, ", ".join(parts)) if parts else name


def cpu_text(name, cores, threads, load):
    return details(short(name), ["%dC/%dT" % (cores, threads) if cores and threads else "",
                                 "%d %%" % load if load is not None else ""])


def ram_text(total_kb, free_kb):
    used = total_kb - free_kb
    return "%s/%s GB (%d %%)" % (decimal(used / 1048576.0), decimal(total_kb / 1048576.0), round(100.0 * used / total_kb))


def gpu_text(name, vram_bytes=None, load=None, temperature=None):
    return details(short(name), ["%s GB" % decimal(round(vram_bytes / 1073741824.0, 1)) if vram_bytes else "",
                                 "%d %%" % load if load is not None else "",
                                 "%d \u00b0C" % temperature if temperature is not None else ""])


def nvidia_gpu(fields):
    memory = number(fields[1])
    return gpu_text(fields[0], memory * 1048576 if memory else None, number(fields[2]), number(fields[3]))


def uptime_text(seconds):
    days, hours = int(seconds) // 86400, int(seconds) % 86400 // 3600
    if days:
        return "%d %s %d h" % (days, DAYS, hours)
    return "%d h %d min" % (hours, int(seconds) % 3600 // 60)


def windows(parts):
    # "os" steht vorne, damit bei knapper Zeit wenigstens die schnellen Werte ankommen.
    script = "[Console]::OutputEncoding = [Text.Encoding]::UTF8\n"
    wanted = ["os" if p == "uptime" else p for p in parts]
    for part in ("os", "ram", "cpu", "gpu"):
        if part in wanted:
            script += POWERSHELL[part] + "\n"
    script = script.replace("NVIDIA_ARGS", " ".join("'%s'" % a for a in NVIDIA))
    rows = {}
    for line in run("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", script], 4.0).splitlines():
        fields = [f.strip() for f in line.split("|")]
        rows.setdefault(fields[0], []).append(fields[1:])

    result = {}
    if "os" in rows:
        result["os"] = short(rows["os"][0][0])
    if "uptime" in rows:
        result["uptime"] = uptime_text(int(rows["uptime"][0][0]))
    if "ram" in rows:
        total, free = [number(v) for v in rows["ram"][0]]
        if total and free is not None:
            result["ram"] = ram_text(total, free)
    if "cpu" in rows:
        name, cores, threads = rows["cpu"][0]
        load = number(rows["load"][0][0]) if "load" in rows else None
        result["cpu"] = cpu_text(name, int(number(cores) or 0), int(number(threads) or 0), load)

    nvidia = [f for f in rows.get("nvidia", []) if len(f) == 4]
    gpus = [nvidia_gpu(f) for f in nvidia]
    known = [f[0] for f in nvidia]
    for row in rows.get("gpu", []):
        if row[0] in known:
            continue
        sizes = [number(v[1]) for v in rows.get("vram", []) if v[0] == row[0]]
        gpus.append(gpu_text(row[0], sizes[0] if sizes else None))
    if gpus:
        result["gpu"] = " + ".join(gpus[:2])
    return result


def cpu_times():
    values = [int(v) for v in read("/proc/stat").split("\n")[0].split()[1:9]]
    return sum(values), values[3] + values[4]  # gesamt, untaetig


def linux_cpu():
    name, threads, cores, chip = "", 0, set(), ""
    for line in read("/proc/cpuinfo").splitlines():
        key, _, value = line.partition(":")
        key, value = key.strip(), value.strip()
        if key == "processor":
            threads += 1
        elif key == "model name":
            name = value
        elif key == "physical id":
            chip = value
        elif key == "core id":
            cores.add((chip, value))
    total, idle = cpu_times()
    time.sleep(0.4)
    total2, idle2 = cpu_times()
    load = round(100.0 * (1 - float(idle2 - idle) / (total2 - total))) if total2 > total else None
    return cpu_text(name or "CPU", len(cores), threads, load)


def linux_gpus():
    nvidia = []
    for line in run("nvidia-smi", NVIDIA, 2.0).splitlines():
        fields = [f.strip() for f in line.split(",")]
        if len(fields) == 4:
            nvidia.append(nvidia_gpu(fields))
    others = []
    for device in find("/sys/class/drm/card[0-9]*/device"):
        vendor = read(device + "/vendor").strip()
        # Anschluesse wie card0-HDMI haben keinen Hersteller.
        if not vendor or (vendor == "0x10de" and nvidia):
            continue
        slot = ""
        for line in read(device + "/uevent").splitlines():
            if line.startswith("PCI_SLOT_NAME="):
                slot = line.split("=", 1)[1]
        if not slot:
            continue
        name = run("lspci", ["-s", slot], 1.0).strip().split(": ", 1)[-1].split(" (rev")[0]
        if name.endswith("]") and "[" in name:
            name = name[name.rindex("[") + 1:-1]
        vram = number(read(device + "/mem_info_vram_total").strip())
        load = number(read(device + "/gpu_busy_percent").strip())
        sensors = find(device + "/hwmon/hwmon*/temp1_input")
        temperature = number(read(sensors[0]).strip()) if sensors else None
        others.append(gpu_text(name or "GPU", vram, load, temperature / 1000 if temperature else None))
    return (nvidia + others)[:2]


def linux(parts):
    result = {}
    if "cpu" in parts:
        result["cpu"] = linux_cpu()
    if "ram" in parts:
        values = dict((l.split(":")[0], l.split()[1]) for l in read("/proc/meminfo").splitlines() if len(l.split()) > 1)
        if "MemTotal" in values and "MemAvailable" in values:
            result["ram"] = ram_text(float(values["MemTotal"]), float(values["MemAvailable"]))
    if "gpu" in parts:
        gpus = linux_gpus()
        if gpus:
            result["gpu"] = " + ".join(gpus)
    if "os" in parts:
        for line in read("/etc/os-release").splitlines():
            if line.startswith("PRETTY_NAME="):
                result["os"] = line.split("=", 1)[1].strip('"')
    if "uptime" in parts:
        seconds = number((read("/proc/uptime").split() or [""])[0])
        if seconds is not None:
            result["uptime"] = uptime_text(seconds)
    return result


def sysinfo(e):
    words = [w.lower() for w in e.args]
    test = "test" in words
    words = [w for w in words if w != "test"]
    known = [key for key, label in LABELS]
    if any(w not in known for w in words):
        irc.echo(USAGE)
        return
    parts = words or SHOW
    values = windows(parts) if WINDOWS else linux(parts)
    line = " \u00b7 ".join("%s: %s" % (label, values[key]) for key, label in LABELS if key in parts and key in values)
    if not line:
        irc.echo(NOTHING)
    elif test:
        irc.echo(line)
    else:
        e.reply(line)


irc.command("sys", sysinfo)
