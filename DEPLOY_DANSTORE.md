# 🚀 How to Deploy DanStore to Vercel

## 1. Important: Rename Directory
You requested to rename the root directory to `DanStore`.
**Please do this manually** in your File Explorer:
1. Close VS Code.
2. Rename `StoreLib-Public` folder to `DanStore`.
3. Open the `DanStore` folder in VS Code.

## 2. GitHub Setup
To connect with GitHub:
1. Initialize Git (in the `DanStore` folder):
   ```powershell
   git init
   git add .
   git commit -m "Initial commit of DanStore"
   ```
2. Create a new Repository on GitHub (e.g., named `DanStore`).
3. Push your code:
   ```powershell
   git remote add origin https://github.com/YOUR_USERNAME/DanStore.git
   git push -u origin master
   ```

## 3. Vercel Deployment (Frontend)
1. Go to [Vercel.com](https://vercel.com) and login.
2. Click **"Add New..."** -> **"Project"**.
3. Import your `DanStore` GitHub repository.
4. **Configuration**:
   - **Framework Preset**: Vite
   - **Root Directory**: `storeWeb` (IMPORTANT: Click Edit and select the `storeWeb` folder!)
   - **Build Command**: `npm run build`
   - **Output Directory**: `dist`
5. Click **Deploy**.

## ⚠️ Critical Backend Note
Your application has two parts:
1. **Frontend (DanStore Web)**: Hosts on Vercel.
2. **Backend (Microsoft Store API)**: Built with .NET. **Vercel CANNOT host .NET backends.**

### To make it "Fully Functional" online:
You must host the `StoreAPI` (Backend) on a service like **Azure App Service**, **Render**, or **Heroku** (using Docker).
- Once hosted, you need to update `storeWeb/src/services/api.ts` to point to your live Backend URL instead of `localhost:5000`.

For now, locally, run `dotnet run` in the root folder, and the Frontend (even if hosted on Vercel locally via `vercel dev` or just `npm run dev`) can connect if configured correctly.
