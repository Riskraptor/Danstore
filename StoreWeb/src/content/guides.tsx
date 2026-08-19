import { ReactNode } from 'react';
import { Link } from 'react-router-dom';

export interface Guide {
  slug: string;
  title: string;
  description: string;
  /** Short teaser shown on the guides index. */
  excerpt: string;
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
    description:
      'MSIX is Microsoft’s modern Windows application package format. Learn what an MSIX file is, how it differs from a traditional installer, and how to install one.',
    excerpt:
      'MSIX is the modern Windows app package format that combines the best of MSI and APPX with clean install and uninstall.',
    updated: 'August 2026',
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
          single, signed container that Windows can install and — importantly — cleanly uninstall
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
          <li><strong>Signed</strong> — every MSIX package is digitally signed; Windows verifies the signature before installing.</li>
          <li><strong>Contained</strong> — apps run with a level of isolation, reducing conflicts between applications.</li>
          <li><strong>Clean uninstall</strong> — removing the app removes its files and per-user changes.</li>
          <li><strong>Bundles</strong> — an <code>.msixbundle</code> can contain multiple architectures (for example x64 and ARM64) so the right build installs automatically.</li>
        </ul>

        <h2>How to install an MSIX</h2>
        <p>
          On Windows 10 (recent versions) and Windows 11, double-click the <code>.msix</code> or{' '}
          <code>.msixbundle</code> file to launch the App Installer, then select <strong>Install</strong>.
          The package must be signed by a certificate your device trusts; enterprise deployments often
          install the signing certificate first.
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
    slug: 'appx-vs-msix',
    title: 'APPX vs MSIX: what’s the difference?',
    description:
      'APPX and MSIX are both Windows app package formats. Learn how they relate, why MSIX superseded APPX, and what it means for installing apps.',
    excerpt:
      'APPX was the original Universal Windows Platform package format; MSIX is its modern successor with broader support.',
    updated: 'August 2026',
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

        <h2>APPX — the original</h2>
        <p>
          APPX was introduced for Universal Windows Platform (UWP) apps distributed through the
          Microsoft Store. It established the signed, containerised model with predictable install and
          uninstall behaviour. Packages use the <code>.appx</code> extension, or{' '}
          <code>.appxbundle</code> when multiple architectures or resources are combined.
        </p>

        <h2>MSIX — the successor</h2>
        <p>
          MSIX builds on APPX and broadens it to package a wider range of Windows applications — not
          only UWP apps but also many traditional desktop apps — while preserving clean install and
          removal. Packages use <code>.msix</code> and <code>.msixbundle</code>.
        </p>

        <h2>Practical differences</h2>
        <ul>
          <li><strong>Scope</strong> — APPX centred on UWP; MSIX targets a broader set of app types.</li>
          <li><strong>Direction</strong> — new tooling and documentation focus on MSIX going forward.</li>
          <li><strong>Compatibility</strong> — supported Windows versions can install both, so you may still encounter <code>.appx</code> packages.</li>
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
    description:
      'A Product ID uniquely identifies an app in the Microsoft Store. Learn where to find it in a Store URL and how to use it with DanStore’s tools.',
    excerpt:
      'The Product ID is the short code in a Microsoft Store link — here’s how to spot it and use it.',
    updated: 'August 2026',
    faqs: [
      {
        q: 'What does a Microsoft Store Product ID look like?',
        a: 'It is a short alphanumeric code, commonly 12 characters, that often begins with “9” — for example the segment after /apps/ in a Microsoft Store website URL.',
      },
      {
        q: 'Where do I find the Product ID?',
        a: 'Open the app’s page on the Microsoft Store website and look at the URL. The Product ID is the code following /apps/ (and before any product name slug).',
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
          Open the app’s page on the Microsoft Store website. The URL contains the Product ID right
          after <code>/apps/</code>. For example, in a URL like{' '}
          <code>https://apps.microsoft.com/detail/9wzdncrfj3tj</code>, the Product ID is{' '}
          <code>9wzdncrfj3tj</code>. It is typically a 12-character alphanumeric code that often starts
          with the digit “9”.
        </p>

        <h2>Using the ID in DanStore</h2>
        <ul>
          <li>Paste it into <Link to="/query">Product query</Link> to view the app’s details.</li>
          <li>Use <Link to="/packages">Package lookup</Link> to see package information.</li>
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
    description:
      'Windows runs on both x64 and ARM64 processors. Learn the difference, how to tell which your PC needs, and what package architectures mean.',
    excerpt:
      'Your PC’s processor decides whether you need an x64 or ARM64 build — here’s how to tell.',
    updated: 'August 2026',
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
          <li><strong>x64</strong> — built for Intel and AMD processors; the most common desktop/laptop architecture.</li>
          <li><strong>ARM64</strong> — built natively for ARM-based Windows PCs; typically more power-efficient on those devices.</li>
          <li><strong>x86</strong> — older 32-bit builds; still seen for some apps.</li>
          <li><strong>neutral</strong> — architecture-independent components.</li>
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
          an ARM64 PC — but a native ARM64 build usually runs faster and more efficiently when one is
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
