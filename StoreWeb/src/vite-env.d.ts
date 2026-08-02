/// <reference types="vite/client" />
/// <reference types="vite-plugin-pwa/react" />
/// <reference types="vite-plugin-pwa/client" />

interface ImportMetaEnv {
  readonly VITE_DONATION_WALLET_ADDRESS?: string;
  readonly VITE_ETHERSCAN_BASE_URL?: string;
  readonly VITE_ETHERSCAN_API_URL?: string;
  readonly VITE_ETHERSCAN_API_KEY?: string;
}
