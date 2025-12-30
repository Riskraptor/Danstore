# 🚀 How to Deploy Backend (StoreAPI) to Render

Since Vercel only supports the Frontend, we will use **Render** to host your .NET Backend.

## 1. Push Changes to GitHub
Make sure you have pushed the latest changes (including the new `Dockerfile`) to GitHub:
```powershell
git add .
git commit -m "Add Dockerfile for Render deployment"
git push
```

## 2. Create Service on Render
1.  Go to **[dashboard.render.com](https://dashboard.render.com)** and log in.
2.  Click **"New +"** and select **"Web Service"**.
3.  Connect your `DanStore` repository.
4.  **Configure the Service**:
    *   **Name**: `danstore-api` (or similar)
    *   **Region**: Choose one close to you (e.g., Oregon, Frankfurt).
    *   **Branch**: `master`
    *   **Runtime**: **Docker** (This is crucial! Do not select .NET Core, select Docker).
    *   **Root Directory**: Leave empty (defaults to repo root).
    *   **Dockerfile Path**: `Dockerfile` (default).
    *   **Instance Type**: Free (if available) or Starter.
5.  **Environment Variables**:
    *   Add `ASPNETCORE_ENVIRONMENT` = `Production`
    *   Render automatically sets a `PORT` variable, but our Dockerfile forces usage of port 8080. If Render asks for a port in settings, set it to `8080`.
6.  Click **"Create Web Service"**.

## 3. Wait for Build
Render will start building your Docker container. This might take a few minutes.
*   You can watch the logs to see the `dotnet publish` command running.
*   Once it says "Live", your backend is ready!

## 4. Get your Backend URL
*   Copy the URL provided by Render (e.g., `https://danstore-api.onrender.com`).

## 5. Connect Frontend to Backend
Now you need to tell your Vercel Frontend where the Backend lives.

1.  Go to your **Vercel Project Settings**.
2.  Go to **Environment Variables**.
3.  Add a new variable:
    *   **Key**: `VITE_API_URL` (Check your `api.ts` file to confirm the variable name used. If it's hardcoded to localhost, you need to change it to use `import.meta.env.VITE_API_URL`).
    *   **Value**: Your Render URL (e.g., `https://danstore-api.onrender.com`).
4.  **Redeploy** your Vercel project for the changes to take effect.
