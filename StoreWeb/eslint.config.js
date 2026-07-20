import js from "@eslint/js";
import globals from "globals";
import reactHooks from "eslint-plugin-react-hooks";
import reactRefresh from "eslint-plugin-react-refresh";
import tseslint from "typescript-eslint";

export default tseslint.config(
  { ignores: ["dist", "dev-dist", "playwright-report", "test-results"] },
  {
    extends: [js.configs.recommended, ...tseslint.configs.recommended],
    files: ["**/*.{ts,tsx}"],
    languageOptions: {
      ecmaVersion: 2020,
      globals: globals.browser,
    },
    plugins: {
      "react-hooks": reactHooks,
      "react-refresh": reactRefresh,
    },
    rules: {
      ...reactHooks.configs.recommended.rules,
      "react-refresh/only-export-components": ["warn", { allowConstantExport: true }],
      "@typescript-eslint/no-unused-vars": "off",
      // shadcn/ui components legitimately re-declare empty interfaces for type slots.
      "@typescript-eslint/no-empty-object-type": "off",
      // Allow `any` for now — incremental migration to `unknown` is tracked separately.
      "@typescript-eslint/no-explicit-any": "warn",
      // `require()` is used inside the tailwind config which Tailwind itself recommends.
      "@typescript-eslint/no-require-imports": "off",
      // `case 'x': const y = ...` is fine and a stylistic preference.
      "no-case-declarations": "off",
    },
  },
);
