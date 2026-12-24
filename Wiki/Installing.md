# Installing

Torch2 has two programs to install:

- the **website**, once
- the **manager**, on every computer that runs game servers. That can be the same computer.

## What you need

| | Website | Manager |
|---|---|---|
| System | Windows or Linux | Windows for Space Engineers servers |
| Runtime | [ASP.NET Core Runtime 10](https://dotnet.microsoft.com/download/dotnet/10.0) | [.NET Runtime 10](https://dotnet.microsoft.com/download/dotnet/10.0) |
| Download | `Torch2-Website` | `Torch2-Manager-win-x64` |

The game needs about 10 GB of disk space. Servers on the same Steam branch share one copy.

The manager also runs on Linux (`Torch2-Manager-linux-x64`), but Space Engineers servers only run on Windows. On Linux it can only run other programs that you list in its settings file.

## 1. Start the website

1. Download `Torch2-Website` from the [releases](https://github.com/Casimir255/Torch2/releases) and unzip it.
2. Start `Torch2.Web.exe`. Its window shows a **setup code**.
3. Open `http://localhost:7076` on the same computer.
4. Enter the setup code, and choose a name and a password of at least 10 characters.

![Creating the first account](images/create-account.png)

## 2. Connect the manager

The setup guide opens after you create your account. It shows the right command for the place you choose.

![The setup guide](images/setup-guide.png)

1. Download `Torch2-Manager-win-x64` and unzip it on the computer for your game servers.
2. Open a terminal in its folder and run the command from the guide. It looks like this:

   ```powershell
   .\Torch2.Manager enroll http://localhost:7076 ABCD-EFGH-JKMN
   ```

3. Start `Torch2.Manager.exe` and keep it open.

To add more computers later, use **Add machine** on the **Machines** page. A code works once, for 15 minutes.

![The command for another machine](images/add-machine.png)

### If the website is on another computer

Use an address that the manager's computer can reach, not `localhost`. Without encryption the command ends with `--allow-http`. Only use that in a network you trust, or [set up HTTPS](The-website#secure-address-https).

![The setup guide for another computer](images/setup-other-computer.png)

## 3. Open the ports

| Port | Who needs it |
|---|---|
| UDP 27016, or the game port of each server | Players |
| TCP 7076, or 7443 with HTTPS | People who use the website, and managers on other computers |

The manager itself needs no open port, because it connects out to the website.

## Keep the manager running

### Windows service

In a terminal opened as administrator:

```powershell
sc.exe create Torch2.Manager binPath= "C:\Torch2\Torch2.Manager.exe" start= auto
```

Use the folder where your manager is. The service's account needs access to that folder, and to a second backup folder if you use one.

### Linux (systemd)

Use a unit with `Type=notify` and `ExecStart=/opt/torch2/Torch2.Manager`.

- If servers should keep running when the manager closes, add `KillMode=process`.
- If servers need more than 90 seconds to save and stop, set a longer `TimeoutStopSec`.

**Next:** [Your first server](Your-first-server)
