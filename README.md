# Dopomoha (Допомога): remote help for family and friends

`dist\Dopomoha.exe` is one file of about 140 KB. It runs on Windows 11 with nothing to install, because it uses the .NET Framework 4.8 that is part of Windows. The same file runs on your PC and on the recipient's PC. All text on screen is Ukrainian.

## How it works

Your PC (the helper) waits for a request on one TCP port. Your router forwards that port to your PC. The recipient's router needs no change.

1. The recipient (the person who gets help) phones you and clicks the green button "Попросити допомоги". This click is their approval.
2. Their app shows a 6-digit code ("Ваш код") and connects to your PC.
3. On your PC, the "Надати допомогу" window is open. You type the code that they read to you and click "Підключитися". You can type the code before or after their request arrives.
4. You see their screen and control the mouse, the keyboard and the clipboard (text only). On their screen, a yellow ring shows where your mouse is, so that they can follow what you point at. The ring lets clicks through. It hides when they move their own mouse, and it comes back when you move yours. A Remote Desktop client does not show cursor moves that come from the app, but it shows the ring.
5. A small yellow bar stays on top of their screen, above the taskbar. They click "Завершити допомогу" to end the session at any time. When your pointer comes near the bar, the bar moves to the other edge of the screen (bottom or top), so that it does not cover what you want to click.

Nothing listens on the recipient's PC, and the app never reconnects by itself. Each session needs a new click and a new code.

## Security

- The code is a one-time password for SPAKE2 (a key exchange that proves both sides know the code). An attacker gets one guess per attempt and cannot test codes offline. After three wrong codes, the recipient must click the button again, and a new code appears.
- All traffic is encrypted with AES-256 and authenticated with HMAC-SHA256. Changed, replayed or reordered data ends the session.
- The app sends only screen pictures, mouse and keyboard events, and clipboard text. Copied files and pictures are ignored, so the app cannot transfer files.
- Settings are in the registry key `HKCU\Software\Dopomoha`. The setup buttons for all users also write `HKLM\Software\Dopomoha` (the helper's address), the `Dopomoha` value in `HKLM\Software\Microsoft\Windows\CurrentVersion\Run`, a copy of the exe in `C:\Program Files\Dopomoha`, a shortcut on the common desktop, and the inbound firewall rule "Допомога (вхідний TCP 47821)".

## The windows

Both windows have no standard title bar. On Windows 11 (build 22621 or later) they use the Mica material and follow the light or dark app theme. On older systems they get a solid background. You drag a window by any empty area.

The main window has these buttons. A setup button that is not done yet has a pulsing yellow glow, which asks the user to press it. If "Animation effects" is off in the Windows accessibility settings, the glow stays still. A button that is already done has no glow and shows a green check mark. It is disabled, except the firewall button, which you can press again.

1. "Перезапустити від імені адміністратора" starts the app again with administrator rights (UAC). Done when the app runs as administrator.
2. "Додати ярлик на робочий стіл для всіх користувачів" puts a shortcut on the desktop of every user. Done when the shortcut exists and points to the copy in Program Files.
3. "Запускати разом з Windows для всіх користувачів" starts the app minimized when any user signs in. Done when the start entry exists.
4. "Додати правила брандмауера для всіх мереж" adds an inbound Windows Firewall rule for TCP port 47821 (or the `--port` value) in the Domain, Private and Public profiles, and the same rule in the local Group Policy store (then it runs `gpupdate /target:computer /force`). Each press removes these rules and makes them again from scratch, because a policy or a tool can change them later. That is why this button stays enabled after it shows the check mark. It also removes inbound rules that block this app. Windows makes such rules when someone clicks "Cancel" in its "allow access" prompt, and a block rule wins over any allow rule. On some PCs, a policy (Group Policy, device management or a tuning tool) makes Windows ignore local rules. Then only the rule in the local Group Policy store takes effect. Done when the rule really takes effect: normally the local rule with no block rule, and on a PC with such a policy, an allow rule for the port in `HKLM\SOFTWARE\Policies\Microsoft\WindowsFirewall\FirewallRules`. If "Block all incoming connections" is on in Windows Security, no rule takes effect, and the button shows a message about it. Only the helper's PC needs this rule, because only the helper's window listens.
5. "Попросити допомоги" shows the code and the instruction to read it to the helper by phone.

Buttons 2, 3 and 4 need administrator rights. Without them, the app asks with UAC. Because other users cannot start a file in your profile, buttons 2 and 3 first copy the exe to `C:\Program Files\Dopomoha` and point there. They also copy the helper's address to `HKLM`, so that every user gets it.

The small "Надати допомогу" button at the bottom opens the helper's window. It shows the router setup steps, the code field and the "Підключитися" button. The app listens on the TCP port only while this window is open.

## Set up your PC (the helper)

1. Copy `Dopomoha.exe` to your PC and start it. To open the helper's window directly, start it with `--helper`.
2. Click "Надати допомогу" at the bottom of the window.
3. Click "Додати правила брандмауера для всіх мереж" in the main window and approve UAC. Without this rule, Windows Defender Firewall asks when the window first listens, and it allows only the network type that you select.
4. On your router, forward TCP port 47821 to the local address that the window shows (for example 192.168.0.105).
5. Give your PC a fixed local address in the router (a DHCP reservation), so that the forward keeps working.
6. Get a name that follows your public address, for example the DDNS service that many routers include. Without DDNS, you must update the address on the recipient's PC each time your provider changes your public IP.

Make sure that your provider does not use CGNAT (one public address shared by many customers). Compare the WAN address on your router status page with the address that a "what is my IP" website shows. If the two are different, port forwarding cannot work from outside. In that case, ask your provider for a public IPv4 address, or use IPv6 if both homes have it.

## Set up the recipient's PC (one time)

1. Copy `Dopomoha.exe` to the PC and start it.
2. Click "Налаштування" and type your DDNS name or public IP with the port, for example `myhome.ddns.net:47821`. Click "Зберегти".
3. If the exe is signed (see "Sign the exe"), make the PC trust your certificate. Copy `tools\Trust-SigningCertificate.ps1` and `cert\Dopomoha-signing.cer` to one folder on the PC. Open PowerShell as administrator in that folder and run `powershell -ExecutionPolicy Bypass -File .\Trust-SigningCertificate.ps1`.
4. Click "Додати ярлик на робочий стіл для всіх користувачів" and "Запускати разом з Windows для всіх користувачів". Approve the UAC prompts. After this, use the shortcut "Допомога" on the desktop.

If you download the exe through a browser or email, Windows SmartScreen can block it. A self-signed certificate does not prevent this, because SmartScreen trusts only certificates from a commercial certificate authority and files with a download history. To prevent this, copy the exe with a USB stick, or open its Properties and select "Unblock".

## Short instruction for the recipient (to print)

> 1. Зателефонуйте помічнику.
> 2. Відкрийте на робочому столі програму «Допомога».
> 3. Натисніть зелену кнопку «Попросити допомоги».
> 4. Продиктуйте помічнику код, який з'явиться на екрані.
> 5. Щоб закінчити, натисніть червону кнопку «Завершити допомогу» вгорі екрана.

## Known limits

- Windows does not let a normal app control windows that run as administrator. To control them, ask the recipient to click "Перезапустити від імені адміністратора" before the request. A UAC prompt ("Do you want to allow this app...") is on the secure desktop: even then, you see a frozen picture and cannot click it. Ask the recipient to click "Так" themselves.
- The port is set with `--port N` on the command line. The helper's window has no port field.
- Ctrl+Alt+Del cannot be sent.
- Sound is not sent.
- With several monitors, you see all of them as one wide picture.
- Keys are sent as physical key positions. The recipient's active keyboard language decides which letter appears.

## Build from source

You need the .NET SDK (any recent version) for its C# compiler. No packages are downloaded.

```powershell
.\build.ps1 -Test
```

The script builds `dist\Dopomoha.exe`, then builds and runs `tests\Tests.cs`. The tests move the mouse pointer and use the clipboard for a moment, and then put both back.

### Sign the exe

You can sign `Dopomoha.exe` with your own self-signed certificate. The signature shows that nobody changed the file after you built it. On a PC that trusts the certificate, UAC shows your name instead of "Unknown publisher".

1. Run `tools\New-SigningCertificate.ps1` one time. It creates the certificate "CN=Igor Zakharov" (use `-Name` for another name), valid for 5 years, in your user store `Cert:\CurrentUser\My`. It exports the public part to `cert\Dopomoha-signing.cer`. The certificate can sign code only. It is not a certificate authority.
2. Back up the private key with the `Export-PfxCertificate` command that the script shows. Keep the `.pfx` file and its password outside the repository. Without the private key, you cannot sign new versions with the same certificate.
3. Run `.\build.ps1 -Test -Sign`. The script finds the private key through the thumbprint in `cert\Dopomoha-signing.cer` and signs with SHA-256. It adds a timestamp from `http://timestamp.digicert.com`, so the signature stays valid after the certificate expires. Only the hash of the file goes to that server. If the server does not answer, the script signs without a timestamp and shows a warning.
4. On each PC that runs the app, run `tools\Trust-SigningCertificate.ps1` as administrator one time. It adds the public certificate to "Trusted Root Certification Authorities" and "Trusted Publishers" of the local computer. To undo this, remove the certificate from both stores in `certlm.msc`.

On a PC that does not trust the certificate, `Get-AuthenticodeSignature` shows the status `UnknownError` ("terminated in a root certificate which is not trusted"). The file is correctly signed, and the status changes to `Valid` after step 4.

Optional command-line options: `--helper` (open the helper's window), `--address host:port`, `--port N`, `--minimized`. The app uses `--install shortcut`, `--install autostart` and `--install firewall` internally, with administrator rights.

## Test plan

### 1. Local test (done)

The automated tests (115 checks) cover the group math, the handshake with right and wrong codes, tampering, the encrypted link, a real screen frame, mouse coordinates on real pixels, the yellow ring that shows the helper's pointer (drawing, position, click-through, and hiding when the parents move their mouse), keys typed into a real text box, the keyboard hook, the clipboard rules, that every UI text is Ukrainian, that both windows draw in the light and dark theme with a transparent background for Mica, the yellow glow (drawn only around buttons that are not done, and repainted on a timer when Windows animations are on), a read-only check of the firewall rules and of the firewall policy state, the parser for policy rules, a syntax check of the PowerShell script that writes the policy rule, the code field, and the helper's flow: a code typed before the request, a wrong code with the tries left, the right code that opens the viewer, and a request that the parents cancel. The test "injected mouse lands on the right pixel (real cursor)" sometimes fails by one pixel at the screen edge. Run the tests again if it does.

The setup buttons for all users change the system, so the automated tests do not run them. Test them by hand (see below).

A live test with two copies on one PC showed these results:

- The request starts and the code appears.
- A wrong code is refused with the number of tries left.
- The right code opens the screen view.
- A click in the view presses the real button on the recipient's screen.
- Ending the session from the recipient's side closes the helper's view with a Ukrainian message.

### 2. Setup buttons (you)

1. Start the app as a normal user. The first three buttons are enabled, without check marks.
2. Click "Додати ярлик на робочий стіл для всіх користувачів" and approve UAC. The button shows a green check mark, and the shortcut is on the desktop.
3. Click "Запускати разом з Windows для всіх користувачів" and approve UAC. The button shows a green check mark. Sign out and in: the app starts minimized.
4. Click "Додати правила брандмауера для всіх мереж" and approve UAC. The button shows a green check mark. In "Windows Defender Firewall with Advanced Security", the inbound rule "Допомога (вхідний TCP 47821)" exists for all profiles.
5. Click "Перезапустити від імені адміністратора" and approve UAC. The app opens again, and all four setup buttons show green check marks and no glow.
6. Sign in as another user. The shortcut works, and "Попросити допомоги" uses the helper's address without new setup.

### 3. Home network test (you)

Use two PCs in your home. Start the helper on PC A. On PC B, set the address to PC A's local address, for example `192.168.0.105:47821`. Then do these checks:

1. Click the green button on PC B. A code appears. On PC A, open "Надати допомогу".
2. Type a wrong code on PC A and click "Підключитися". The message shows "Залишилося спроб: 2".
3. Type the right code. You see PC B's screen.
4. Move the mouse, click, double-click, right-click, drag a window, and scroll. On PC B, a yellow ring follows your mouse. Move the mouse on PC B: the ring hides.
5. Open Notepad on PC B and type with English and Ukrainian layouts. Try Alt+Tab, the Windows key, Ctrl+C and Ctrl+V.
6. Copy text on PC A and paste it on PC B. Then copy text on PC B and paste it on PC A.
7. Copy a file in Explorer on PC A and try to paste it on PC B. Nothing must be pasted.
8. Click "Завершити допомогу" on PC B. The session ends on both PCs.
9. Start again and end with "Завершити сеанс" on PC A.

### 4. Internet test (you)

Most routers cannot connect to their own public address from inside the home network. For the first internet test, put PC B on a phone hotspot. Then repeat the checks above with the DDNS name or public IP. After that, do one real session with your parents by phone.
