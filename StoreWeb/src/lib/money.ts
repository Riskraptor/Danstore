/**
 * Formats an amount in an ISO-4217 currency for display, falling back to a
 * plain "12.00 USD" when the runtime does not know the code.
 */
export const formatMoney = (amount: number, currency: string, locale?: string): string => {
  const safeAmount = Number.isFinite(amount) ? amount : 0;
  try {
    return new Intl.NumberFormat(locale, {
      style: 'currency',
      currency,
      minimumFractionDigits: Number.isInteger(safeAmount) ? 0 : 2,
      maximumFractionDigits: 2,
    }).format(safeAmount);
  } catch {
    return `${safeAmount.toFixed(2)} ${currency}`;
  }
};
