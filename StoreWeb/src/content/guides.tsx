import { ReactNode } from 'react';
import { Link } from 'react-router-dom';

export interface Guide {
  slug: string;
  title: string;
  /** Compact title for the footer. */
  shortTitle: string;
  description: string;
  /** Short teaser shown on the guides index. */
  excerpt: string;
  /** When the guide's text last changed (ISO date), shown on the page and in sitemap.xml. */
  updated: string;
  /** Real Q&A used both on-page and for FAQPage structured data. */
  faqs?: { q: string; a: string }[];
  body: ReactNode;
}

// Original, accurate reference content. No fabricated facts or figures.
export const GUIDES: Guide[] = [
  {
    slug: 'what-is-msix',
    title: 'What is an MSIX file?',
    shortTitle: 'What is an MSIX file?',
    description:
      'MSIX is Microsoft’s modern Windows application package format. Learn what an MSIX file is, how it differs from a traditional installer, and how to install one.',
    excerpt:
      'MSIX is the modern Windows app package format that combines the best of MSI and APPX with clean install and uninstall.',
    updated: '2026-10-25',
    faqs: [
      {
        q: 'What is the .msix file extension?',
        a: 'An MSIX file is a Windows application package that bundles an app, its resources, and a manifest into a single container that Windows can install and cleanly uninstall.',
      },
      {
        q: 'How do I install an MSIX file?',
        a: 'On a supported version of Windows 10 or 11, double-click the .msix (or .msixbundle) file to open the App Installer, then choose Install. The app must be signed by a certificate your PC trusts.',
      },
      {
        q: 'Is MSIX safe?',
        a: 'MSIX apps run in a lightweight container and must be digitally signed, which improves integrity. As with any software, only install packages from sources you trust.',
      },
    ],
    body: (
      <>
        <h1>What is an MSIX file?</h1>
        <p>
          <strong>MSIX</strong> is Microsoft’s modern packaging format for Windows applications. An
          MSIX file bundles an application’s executables, libraries, resources, and a manifest into a
          single, signed container that Windows can install and, importantly, cleanly uninstall
          without leaving artefacts behind.
        </p>

        <h2>Why MSIX exists</h2>
        <p>
          Traditional installers (like classic MSI or custom setup executables) can scatter files and
          registry entries across the system, making clean removal difficult. MSIX was designed to
          combine the reliability of MSI with the containerisation of the older APPX format, giving a
          predictable install/uninstall lifecycle.
        </p>

        <h2>Key characteristics</h2>
        <ul>
          <li><strong>Signed:</strong> every MSIX package is digitally signed; Windows verifies the signature before installing.</li>
          <li><strong>Contained:</strong> apps run with a level of isolation, reducing conflicts between applications.</li>
          <li><strong>Clean uninstall:</strong> removing the app removes its files and per-user changes.</li>
          <li><strong>Bundles:</strong> an <code>.msixbundle</code> can contain multiple architectures (for example x64 and ARM64) so the right build installs automatically.</li>
        </ul>

        <h2>How to install an MSIX</h2>
        <p>
          On Windows 10 (recent versions) and Windows 11, double-click the <code>.msix</code> or{' '}
          <code>.msixbundle</code> file to launch the App Installer, then select <strong>Install</strong>.
          The package must be signed by a certificate your device trusts; Microsoft Store packages are.
        </p>
        <p>
          Many apps also need <strong>dependencies</strong>: framework packages such as{' '}
          <code>Microsoft.VCLibs</code> or <code>Microsoft.UI.Xaml</code>, built for your processor. Install
          those first, or the app fails with an error naming the missing framework. PowerShell’s{' '}
          <code>Add-AppxPackage</code> installs them all, step by step in{' '}
          <Link to="/guides/install-msix-powershell">How to install an MSIX or APPX file with PowerShell</Link>.
          If an install fails, see <Link to="/guides/fix-app-package-install-errors">Fixing errors when installing an app package</Link>.
        </p>

        <h2>Related</h2>
        <p>
          Curious how MSIX compares to the older format? Read{' '}
          <Link to="/guides/appx-vs-msix">APPX vs MSIX</Link>. To inspect a package’s details, try the{' '}
          <Link to="/packages">package lookup</Link> tool.
        </p>
      </>
    ),
  },
  {
    slug: 'install-msix-powershell',
    title: 'How to install an MSIX or APPX file with PowerShell',
    shortTitle: 'Install with PowerShell',
    description:
      'Install an MSIX, APPX or bundle with Add-AppxPackage: dependencies first, then the app, plus how to check, update and remove it, and install it for every user.',
    excerpt:
      'Add-AppxPackage installs any package file, including the dependencies the App Installer can’t fetch for you.',
    updated: '2026-10-25',
    faqs: [
      {
        q: 'Do I need administrator rights to run Add-AppxPackage?',
        a: 'No. Add-AppxPackage installs the app for your own account, which needs no administrator rights. Installing it for every account on the PC with Add-AppxProvisionedPackage does.',
      },
      {
        q: 'Why does Add-AppxPackage say a framework could not be found?',
        a: 'The app needs a dependency, such as Microsoft.VCLibs or Microsoft.UI.Xaml, that is not installed. Install the dependency package for your processor first, or pass it with -DependencyPath. DanStore lists the dependencies under each app.',
      },
      {
        q: 'How do I uninstall an app installed with PowerShell?',
        a: 'Like any other app: from Settings › Apps, or in PowerShell with Get-AppxPackage *Name* | Remove-AppxPackage.',
      },
    ],
    body: (
      <>
        <h1>How to install an MSIX or APPX file with PowerShell</h1>
        <p>
          Double-clicking a package opens the App Installer, which is fine for a single file. When an app needs
          dependencies, or the App Installer isn’t there, PowerShell’s <code>Add-AppxPackage</code> does the job. It comes
          with Windows 10 and 11, so there is nothing else to install.
        </p>

        <h2>1. Get the right files</h2>
        <p>
          Look the app up in the <Link to="/packages">package lookup</Link> and pick your processor. DanStore marks the files
          your PC needs <strong>For your PC</strong>: the app package (often an <code>.msixbundle</code>) and one build of each
          dependency.
        </p>
        <p>
          Microsoft serves the files without their names, so browsers save them under a random one. Rename each file to the
          name DanStore shows under it, keeping the extension (<code>.appx</code>, <code>.msix</code>,{' '}
          <code>.msixbundle</code>), so Windows recognises it. The <strong>download script</strong> on the packages page names
          the files for you and checks each one against Microsoft’s SHA-256.
        </p>

        <h2>2. Install the dependencies</h2>
        <p>
          Open PowerShell in the folder with the files: in File Explorer, right-click the folder and choose{' '}
          <strong>Open in Terminal</strong>. Then install each dependency, for example:
        </p>
        <pre>
          <code>{'Add-AppxPackage -Path .\\Microsoft.VCLibs.140.00.UWPDesktop_14.0.33728.0_x64__8wekyb3d8bbwe.appx'}</code>
        </pre>

        <h2>3. Install the app</h2>
        <pre>
          <code>{'Add-AppxPackage -Path .\\Microsoft.WindowsTerminal_3001.24.12741.0_8wekyb3d8bbwe.msixbundle'}</code>
        </pre>
        <p>
          Or install the app and its dependencies in one command with <code>-DependencyPath</code>:
        </p>
        <pre>
          <code>{'Add-AppxPackage -Path .\\App.msixbundle -DependencyPath .\\Dependency1.appx, .\\Dependency2.appx'}</code>
        </pre>
        <p>
          The app then appears in the Start menu. If PowerShell reports an error, see{' '}
          <Link to="/guides/fix-app-package-install-errors">Fixing errors when installing an app package</Link>.
        </p>

        <h2>Check, update and remove</h2>
        <ul>
          <li>
            <strong>Is it installed?</strong> <code>Get-AppxPackage -Name *WindowsTerminal*</code> shows the installed version.
          </li>
          <li>
            <strong>Update:</strong> install the newer package the same way. Windows replaces the old version and keeps the
            app’s data.
          </li>
          <li>
            <strong>Remove:</strong> uninstall it from <strong>Settings › Apps</strong>, or run{' '}
            <code>Get-AppxPackage *WindowsTerminal* | Remove-AppxPackage</code>.
          </li>
        </ul>

        <h2>Installing for every user</h2>
        <p>
          <code>Add-AppxPackage</code> installs for your account only. To make an app available to every account on the PC,
          an administrator can provision it instead. Each account then gets the app when it next signs in.
        </p>
        <pre>
          <code>{'Add-AppxProvisionedPackage -Online -PackagePath .\\App.msixbundle -DependencyPackagePath .\\Dependency1.appx -SkipLicense'}</code>
        </pre>

        <h2>What can’t be installed this way</h2>
        <ul>
          <li>
            <strong>Encrypted packages</strong> (<code>eappx</code>, <code>emsixbundle</code>, mostly games) are licensed
            through the Store, and only the Store can install them.
          </li>
          <li>
            <strong>Paid apps</strong> may install but need a licence from your Microsoft account to start.
          </li>
        </ul>
      </>
    ),
  },
  {
    slug: 'fix-app-package-install-errors',
    title: 'Fixing errors when installing an app package',
    shortTitle: 'Fix install errors',
    description:
      'What the common Add-AppxPackage and App Installer errors mean (0x80073CF3, 0x80073D06, 0x80073D02) and how to fix a missing dependency or the wrong processor build.',
    excerpt:
      'Most failed installs are a missing framework or a build for the wrong processor. Here’s how to read the error and fix it.',
    updated: '2026-10-25',
    faqs: [
      {
        q: 'What does error 0x80073CF3 mean?',
        a: 'The package failed validation, most often because a framework it needs is not installed. The full message names the framework, the processor architecture and the minimum version: install that framework first, then the app.',
      },
      {
        q: 'What does error 0x80073D06 mean?',
        a: 'A newer version of the same app is already installed, and Windows will not replace it with an older one. Remove the installed app first if you really want the older version.',
      },
    ],
    body: (
      <>
        <h1>Fixing errors when installing an app package</h1>
        <p>
          When <code>Add-AppxPackage</code> or the App Installer refuses a package, the error code and message say why. The
          most common causes are a missing dependency and a build for the wrong processor.
        </p>

        <h2>“Depends on a framework that could not be found” (0x80073CF3)</h2>
        <p>The message reads something like this:</p>
        <pre>
          <code>
            {'Windows cannot install package ... because this package depends on a framework that could not be found. Provide the framework "Microsoft.VCLibs.140.00.UWPDesktop" published by "CN=Microsoft Corporation, ..." with neutral or x64 processor architecture and minimum version 14.0.30704.0, along with this package to install.'}
          </code>
        </pre>
        <p>It names three things: the framework, the processor architecture and the minimum version. To fix it:</p>
        <ol>
          <li>
            Look the app up in the <Link to="/packages">package lookup</Link>. The framework is listed under{' '}
            <strong>Dependencies</strong>.
          </li>
          <li>Download the build for the architecture in the message (on most PCs, x64) at that version or newer.</li>
          <li>
            Install it with <code>Add-AppxPackage</code>, then install the app again.
          </li>
        </ol>
        <p>
          Apps often need several frameworks (VCLibs, UI.Xaml, .NET Native and others), and the message names one at a time.
          The files DanStore marks <strong>For your PC</strong> already include every dependency the app lists.
        </p>

        <h2>A newer version is already installed (0x80073D06)</h2>
        <p>
          Windows won’t replace an installed app with an older version. To go back to an older one, remove the installed
          app first (<code>Get-AppxPackage *Name* | Remove-AppxPackage</code>), then install the older package. Removing an
          app also removes its local data.
        </p>

        <h2>The app is in use (0x80073D02)</h2>
        <p>
          The package couldn’t be updated because the app, or something it uses, is running. Close the app (check the
          notification area too) and try again.
        </p>

        <h2>The wrong processor build</h2>
        <p>
          An <code>arm64</code> package won’t install on an Intel or AMD PC, and dependencies must match the PC: an x64 PC
          needs the x64 build of each framework (a few apps want the x86 one as well). See{' '}
          <Link to="/guides/x64-vs-arm64">x64 vs ARM64</Link> to check which your PC has.
        </p>

        <h2>“Not a valid app package”, or nothing happens</h2>
        <p>
          A file saved under a random name has no extension, so Windows doesn’t recognise it. Rename it to the name DanStore
          shows under the file, ending in <code>.appx</code>, <code>.msix</code> or <code>.msixbundle</code>, and try again.
          Check the download finished too: the file’s SHA-256, in its details on DanStore, must match.
        </p>

        <h2>Encrypted packages</h2>
        <p>
          Packages of type <code>eappx</code> or <code>emsixbundle</code> are encrypted (mostly games). Only the Microsoft
          Store can install them; no PowerShell command will.
        </p>

        <h2>Reading the full log</h2>
        <p>
          When the message isn’t enough, the error in PowerShell includes an activity ID. Pass it to{' '}
          <code>Get-AppPackageLog -ActivityID</code> to see every step of the failed install.
        </p>
      </>
    ),
  },
  {
    slug: 'install-store-apps-without-store',
    title: 'How to install Microsoft Store apps without the Store',
    shortTitle: 'Install without the Store',
    description:
      'Download a Microsoft Store app’s package files and install them on a PC without the Store: Windows LTSC or Server, offline PCs, or where the Store is blocked.',
    excerpt:
      'No Store on the PC, or no internet there? Download the package files on another machine and install them directly.',
    updated: '2026-10-25',
    faqs: [
      {
        q: 'Can I install Microsoft Store apps on Windows LTSC?',
        a: 'Often, yes. Download the app’s package and its dependencies for your processor, then install them with Add-AppxPackage. Apps that depend on Store licensing (paid apps, encrypted games) won’t work this way.',
      },
      {
        q: 'Will apps installed this way update automatically?',
        a: 'Not without the Store. Look for a newer version now and then and install it the same way: Windows upgrades the app in place and keeps its data.',
      },
    ],
    body: (
      <>
        <h1>How to install Microsoft Store apps without the Store</h1>
        <p>
          Some PCs have no Microsoft Store: Windows LTSC and Windows Server editions, work PCs where it is blocked, and
          machines with no internet connection. Most Store apps are ordinary package files underneath, and Windows can
          install those directly.
        </p>

        <h2>What you need</h2>
        <ul>
          <li>A computer with internet access to download the files. It can be a different one.</li>
          <li>
            Windows 10 or 11 on the PC you install on. PowerShell’s <code>Add-AppxPackage</code> comes with it.
          </li>
          <li>
            The app’s Product ID or Store link. Search for the app on <Link to="/">DanStore</Link>, or see{' '}
            <Link to="/guides/find-microsoft-store-product-id">How to find a Product ID</Link>.
          </li>
        </ul>

        <h2>Steps</h2>
        <ol>
          <li>
            Open the app in the <Link to="/packages">package lookup</Link>.
          </li>
          <li>Pick the processor of the PC you will install on, which may not be the one you are browsing on.</li>
          <li>
            Download the files marked <strong>For your PC</strong>, or use the download script: it saves them under their
            real names and checks each SHA-256.
          </li>
          <li>Copy the files to the other PC if needed; a USB stick works.</li>
          <li>
            Install the dependencies, then the app, as described in{' '}
            <Link to="/guides/install-msix-powershell">How to install an MSIX or APPX file with PowerShell</Link>.
          </li>
        </ol>

        <h2>Apps that come as installers</h2>
        <p>
          Some Store apps, such as VLC and Visual Studio Code, are distributed as the publisher’s own <code>.exe</code> or{' '}
          <code>.msi</code> installer. DanStore lists those files too: run them like any installer. The silent install
          switch in a file’s details installs it without prompts.
        </p>

        <h2>Limits</h2>
        <ul>
          <li>
            <strong>Licences:</strong> free apps generally work. Paid apps, and some free ones that check their licence with
            the Store, may install but refuse to start.
          </li>
          <li>
            <strong>Encrypted packages:</strong> many games ship as <code>eappx</code> or <code>emsixbundle</code>, which only
            the Store can install.
          </li>
          <li>
            <strong>Updates:</strong> without the Store, apps don’t update themselves. Install a newer package the same way
            when you want one; Windows upgrades the app and keeps its data.
          </li>
        </ul>

        <h2>Another way: winget</h2>
        <p>
          On PCs with the App Installer, <code>winget install --id 9NKSQGP7F2NH --source msstore</code> installs a Store app
          from the command line. It uses the Microsoft Store’s catalogue and licensing behind the scenes, so it may not work
          where the Store is missing or blocked.
        </p>
      </>
    ),
  },
  {
    slug: 'appx-vs-msix',
    title: 'APPX vs MSIX: what’s the difference?',
    shortTitle: 'APPX vs MSIX',
    description:
      'APPX and MSIX are both Windows app package formats. Learn how they relate, why MSIX superseded APPX, and what it means for installing apps.',
    excerpt:
      'APPX was the original Universal Windows Platform package format; MSIX is its modern successor with broader support.',
    updated: '2026-08-19',
    faqs: [
      {
        q: 'Is APPX the same as MSIX?',
        a: 'They are closely related. APPX was the original packaging format for Universal Windows Platform apps. MSIX is its successor, extending the model to support more application types while keeping clean install/uninstall.',
      },
      {
        q: 'Can Windows still install APPX files?',
        a: 'Yes, supported Windows versions can still install .appx and .appxbundle packages, but new packaging generally targets MSIX.',
      },
    ],
    body: (
      <>
        <h1>APPX vs MSIX</h1>
        <p>
          Both <strong>APPX</strong> and <strong>MSIX</strong> are container formats for Windows
          applications, and they share much of the same underlying design. The short version: APPX
          came first, and MSIX is its modern successor.
        </p>

        <h2>APPX: the original</h2>
        <p>
          APPX was introduced for Universal Windows Platform (UWP) apps distributed through the
          Microsoft Store. It established the signed, containerised model with predictable install and
          uninstall behaviour. Packages use the <code>.appx</code> extension, or{' '}
          <code>.appxbundle</code> when multiple architectures or resources are combined.
        </p>

        <h2>MSIX: the successor</h2>
        <p>
          MSIX builds on APPX and broadens it to package a wider range of Windows applications, not
          only UWP apps but also many traditional desktop apps, while preserving clean install and
          removal. Packages use <code>.msix</code> and <code>.msixbundle</code>.
        </p>

        <h2>Practical differences</h2>
        <ul>
          <li><strong>Scope:</strong> APPX centred on UWP; MSIX targets a broader set of app types.</li>
          <li><strong>Direction:</strong> new tooling and documentation focus on MSIX going forward.</li>
          <li><strong>Compatibility:</strong> supported Windows versions can install both, so you may still encounter <code>.appx</code> packages.</li>
        </ul>

        <h2>Which will I see?</h2>
        <p>
          When you inspect an app with the <Link to="/packages">package lookup</Link>, the listed
          package type tells you the format. Older Store apps may still surface as APPX; newer ones
          typically use MSIX. For a primer on MSIX itself, see{' '}
          <Link to="/guides/what-is-msix">What is an MSIX file?</Link>
        </p>
      </>
    ),
  },
  {
    slug: 'find-microsoft-store-product-id',
    title: 'How to find a Microsoft Store Product ID',
    shortTitle: 'Find a Product ID',
    description:
      'A Product ID uniquely identifies an app in the Microsoft Store. Learn where to find it in a Store URL and how to use it with DanStore’s tools.',
    excerpt:
      'The Product ID is the short code in a Microsoft Store link. Here’s how to spot it and use it.',
    updated: '2026-10-25',
    faqs: [
      {
        q: 'What does a Microsoft Store Product ID look like?',
        a: 'It is a 12-character code of letters and digits that usually begins with “9” or “XP”, such as 9NKSQGP7F2NH. It is the last part of an app’s Microsoft Store web link.',
      },
      {
        q: 'Where do I find the Product ID?',
        a: 'Open the app’s page on the Microsoft Store website and look at the URL: the Product ID follows /detail/ (or /apps/ in older links). In the Store app, Share › Copy link gives the same URL.',
      },
    ],
    body: (
      <>
        <h1>How to find a Microsoft Store Product ID</h1>
        <p>
          A <strong>Product ID</strong> is the short code the Microsoft Store uses to uniquely
          identify an application. It is the most reliable way to look an app up, because names can be
          duplicated or localised.
        </p>

        <h2>From a Store website URL</h2>
        <p>
          Open the app’s page on the Microsoft Store website. The URL ends with the Product ID, right
          after <code>/detail/</code>. For example, in <code>https://apps.microsoft.com/detail/9wzdncrfj3tj</code>{' '}
          the Product ID is <code>9wzdncrfj3tj</code>. Older links put it after <code>/apps/</code>, as in{' '}
          <code>microsoft.com/store/apps/9wzdncrfj3tj</code>. A Product ID has 12 letters and digits and
          usually starts with <code>9</code> or <code>XP</code> (letter case doesn’t matter).
        </p>

        <h2>From the Store app</h2>
        <p>
          In the Microsoft Store app, open the app’s page and choose <strong>Share</strong>, then copy the
          link: it contains the Product ID in the same way.
        </p>

        <h2>Using the ID in DanStore</h2>
        <p>You don’t have to cut the ID out yourself: every DanStore tool accepts the whole Store link.</p>
        <ul>
          <li>Paste it into <Link to="/query">App details</Link> to see the app’s publisher, requirements and identifiers.</li>
          <li>Use the <Link to="/packages">package lookup</Link> to list and download its package files.</li>
          <li>Use the <Link to="/convert">ID converter</Link> to translate between identifier formats.</li>
        </ul>

        <h2>Other identifier types</h2>
        <p>
          Windows apps can also be referenced by a <strong>Package Family Name</strong> or other
          Microsoft identifiers. DanStore’s converter helps translate between these formats when you
          have one but need another.
        </p>
      </>
    ),
  },
  {
    slug: 'x64-vs-arm64',
    title: 'x64 vs ARM64 Windows apps: which do I need?',
    shortTitle: 'x64 vs ARM64',
    description:
      'Windows runs on both x64 and ARM64 processors. Learn the difference, how to tell which your PC needs, and what package architectures mean.',
    excerpt:
      'Your PC’s processor decides whether you need an x64 or ARM64 build. Here’s how to tell.',
    updated: '2026-08-19',
    faqs: [
      {
        q: 'How do I know if my PC is x64 or ARM64?',
        a: 'Open Settings › System › About and check “System type” / device specifications. It will indicate an x64-based processor or an ARM-based processor.',
      },
      {
        q: 'Can an ARM64 PC run x64 apps?',
        a: 'Modern Windows on ARM includes emulation that can run many x64 apps, but a native ARM64 build generally performs better and uses less power when available.',
      },
    ],
    body: (
      <>
        <h1>x64 vs ARM64 Windows apps</h1>
        <p>
          Windows applications are built for a specific processor <strong>architecture</strong>. The
          two you’ll most often see today are <strong>x64</strong> (Intel/AMD 64-bit) and{' '}
          <strong>ARM64</strong> (64-bit ARM, used by many newer thin-and-light and Copilot+ PCs).
        </p>

        <h2>What the difference means</h2>
        <ul>
          <li><strong>x64:</strong> built for Intel and AMD processors; the most common desktop/laptop architecture.</li>
          <li><strong>ARM64:</strong> built natively for ARM-based Windows PCs; typically more power-efficient on those devices.</li>
          <li><strong>x86:</strong> older 32-bit builds; still seen for some apps.</li>
          <li><strong>neutral:</strong> architecture-independent components.</li>
        </ul>

        <h2>How to tell what your PC needs</h2>
        <p>
          Open <strong>Settings › System › About</strong> and check the “System type” or device
          specification. It will say whether you have an x64-based processor or an ARM-based
          processor. Choose the matching app build where you can.
        </p>

        <h2>Emulation</h2>
        <p>
          Windows on ARM can run many x64 apps through emulation, so an x64 build often still works on
          an ARM64 PC, but a native ARM64 build usually runs faster and more efficiently when one is
          offered.
        </p>

        <h2>Seeing architectures in DanStore</h2>
        <p>
          When you run a <Link to="/packages">package lookup</Link>, each package lists its
          architecture (x64, ARM64, x86, or neutral) so you can pick the right one for your device.
        </p>
      </>
    ),
  },
];

export const getGuide = (slug?: string): Guide | undefined =>
  GUIDES.find((g) => g.slug === slug);
