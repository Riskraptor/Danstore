# 🚀 How to Deploy Backend to MonsterASP.NET (Free, No Credit Card)

Since you need a **free** option that **does not require a credit card**, **MonsterASP.NET** is the best choice for hosting .NET applications.

## 1. Create a Free Account
1.  Go to **[MonsterASP.NET](https://www.monsterasp.net)**.
2.  Sign up for the **Free Hosting** plan.
    *   **No Credit Card required.**
    *   **Unlimited** bandwidth for the free tier.

## 2. Create a Database (Optional) & Website
1.  Once logged in to the Control Panel, create a **New Website**.
    *   Save the **FTP Host**, **Username**, and **Password** they give you. You will need these!

## 3. Publish StoreAPI Locally
You need to build your backend into a folder that can be uploaded.

1.  Open your terminal in VS Code `DanStore` folder.
2.  Run this command to publish the backend:
    ```powershell
    cd StoreAPI
    dotnet publish -c Release -o ./publish
    ```
    *   This creates a `publish` folder inside `StoreAPI` with all the files needed.

## 4. Upload Files via FTP
You can use a tool like **FileZilla** or simply use **Windows File Explorer**.

### Using Windows File Explorer:
1.  Open **This PC** or any folder.
2.  In the address bar at the top, type your FTP address (e.g., `ftp://ftp.monsterasp.net`).
3.  Enter the **Username** and **Password** from MonsterASP.
4.  You should see an empty folder (or `wwwroot`).
5.  **Copy all files** from your local `StoreAPI/publish` folder.
6.  **Paste them** into the FTP folder.

## 5. Get Your URL
1.  In the MonsterASP Control Panel, look for your **Temporary Domain** or **Website URL**.
2.  Visit that URL (e.g., `http://danstore.monsterasp.net/api/search?query=calc`).
3.  If you see JSON data, it works!

## 6. Update Frontend
1.  Copy your new MonsterASP backend URL.
2.  Go to **Vercel** -> **Project Settings** -> **Environment Variables**.
3.  Update `VITE_API_URL` to your new MonsterASP URL.
4.  Redeploy Vercel.

---

### ⚠️ Important Note regarding Static Files
MonsterASP will host your API. By default, it might also try to serve the Frontend if you uploaded the `wwwroot` from the publish folder.
*   **We only need the API here**.
*   The connection flow is: **User -> Vercel (Frontend) -> MonsterASP (Backend)**.
