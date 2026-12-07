// Two small functions of orders.js, kept as they were. Both look replaceable by something built in, and both
// replacements change what users see: parseFloat('2,5') is 2, and Intl.NumberFormat writes 349.005 as
// "349,01 €" with a no-break space where toFixed gives "349,00 €" with a plain one.
export function parseNumber(text: string): number {
  return parseFloat(text.replace(',', '.')) || 0;
}

export function formatMoney(value: number): string {
  const [whole, cents] = value.toFixed(2).split('.');
  return `${whole.replace(/\B(?=(\d{3})+(?!\d))/g, '.')},${cents} €`;
}
