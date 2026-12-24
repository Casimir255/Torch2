# The website

**Website settings** has what belongs to the website itself. It counts for everyone who uses it.

![The website settings](images/website-settings.png)

## Help on every page

The round **i** buttons explain a page, a setting or a word, such as sim speed. Click one to open it, and click anywhere else to close it.

![An explanation on the backups page](images/hint.png)

## On a phone

The website works on a phone too. The pages of a server are in a list there, behind the button with the current page's name.

<img src="images/phone.png" alt="The pages of a server on a phone" width="300">

## Users

Add people on the **Users** page and give them [roles](Roles-and-permissions), which say what they can do. The first user is the owner and can do everything. Somebody without a role sees no servers.

In the menu of a user, you can change their password or sign them out everywhere. Both close the pages they have open at once. Your own password is also in the menu with your name, at the top of the page. To change it, you need your current one.

![The users of the website](images/users.png)

### Nobody can sign in

Run this on the website's computer, in the website's folder. It shows a new password for that user:

```powershell
.\IgniteWebUI reset-password <name>
```

## Look

Choose the colours under **Website settings**. Everyone picks light or dark for themselves, at the top of the page.

![The home page in light colours](images/home-light.png)

## Secure address (HTTPS)

HTTPS encrypts passwords and everything else on the way to the website. You need a certificate for the website's name.

1. Under **Secure address (HTTPS)**, choose one `.pfx` file, or the certificate and its key together (`.pem`, `.crt`, `.key`).
2. Restart the website.
3. Open `https://<its name>:7443` and sign in there.
4. Turn on **Send visitors to the secure address**.

If something is wrong with the certificate, `http://localhost:7076` on the website's own computer always works. Leave all this empty when a reverse proxy already does the encryption.

![The secure address and the backup of the website](images/website-https-backup.png)

## Backup of the website

The website copies its users, machines, mod lists, players, dashboards, plugins and settings every day, and keeps the last 7. They are on the same computer, so also **Download** one now and then and store it somewhere else. Keep it private.

To restore one:

1. Close the website.
2. Unpack the zip file into the folder with `IgniteWebUI.yml`, and replace the files there.
3. Start the website. Everyone signs in with the password they had then.

The certificate isn't in the backup, and neither are plugins that you put in the website's own `Plugins` folder.

## Change the port

Set `port` in `IgniteWebUI.yml` and restart the website. `httpsPort` changes the secure one.
