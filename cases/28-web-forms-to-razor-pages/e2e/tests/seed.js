// The data every version starts with, written out a second time on purpose: the tests state what a user sees,
// they do not ask the application what it should show. Mirrors Data/Store.cs.
const names = [
  'Albrecht Werkzeugbau GmbH', 'Bergmann & Söhne KG', 'Clausen Verpackungen GmbH', 'Dörfler Bürotechnik',
  'Eisenwerk Fuchs AG', 'Falkenberg Logistik GmbH', 'Gärtner Messtechnik', 'Hansa Kartonagen GmbH',
  'Ilmenau Präzision GmbH', 'Jäger Industriebedarf', 'Köhler & Partner', 'Lindner Folien GmbH',
  'Müller Maschinenbau GmbH', 'Nordpack GmbH', 'Österle Reinigungsservice', 'Petersen Paletten KG',
  'Quast Elektrowerkzeuge', 'Richter Büromöbel GmbH', 'Schäfer Transporte', 'Thalheim Toner & Papier',
  'Ulmer Wartungsdienst GmbH', 'Vogel Handwerkzeug', 'Weiß Verpackungstechnik', 'Xaver Huber GmbH',
  'Yildiz Gebäudeservice', 'Zeller Papiergroßhandel', 'Ahlers Schraubtechnik GmbH', 'Brandt Fördertechnik',
  'Cordes Bürobedarf', 'Diekmann Kartonagen', 'Engel Spedition GmbH', 'Friedrich Messgeräte',
  'Großmann Folienwerk', 'Hartmann Werkzeuge GmbH', 'Immel Wartung & Service', 'Jansen Toner-Service',
  'Kruse Palettenhandel GmbH',
];
const cities = ['Hamburg', 'München', 'Köln', 'Leipzig', 'Nürnberg', 'Bremen', 'Düsseldorf', 'Würzburg'];
const categories = ['Werkzeug', 'Verpackung', 'Bürobedarf', 'Dienstleistung'];
const subcategories = {
  Werkzeug: ['Handwerkzeug', 'Elektrowerkzeug', 'Messtechnik'],
  Verpackung: ['Kartonagen', 'Folien', 'Paletten'],
  Bürobedarf: ['Papier', 'Toner', 'Möbel'],
  Dienstleistung: ['Wartung', 'Reinigung', 'Transport'],
};
const paymentTerms = ['14 Tage netto', '30 Tage netto', '60 Tage netto', 'Vorkasse'];

const pad = (n) => String(n).padStart(2, '0');

const suppliers = names.map((name, i) => {
  const id = i + 1;
  const category = categories[i % 4];
  const blocked = id % 6 === 0;
  const iban = id % 5 === 0 ? '' : `DE${10 + id}5001051700000${10000 + id * 37}`;
  const changed = new Date(Date.UTC(2026, 0, 1 + id * 3));
  return {
    id,
    number: `L-${10000 + id}`,
    name,
    city: cities[(i * 3) % 8],
    phone: id % 4 === 0 ? '' : `0${30 + id} 55${1000 + id * 11}`,
    category,
    subcategory: subcategories[category][i % 3],
    paymentTerms: paymentTerms[i % 3],
    rating: blocked ? 'C' : (id % 7 === 0 && iban !== '' ? 'A' : 'B'),
    limit: 500 * (id % 7 + 1) + (id % 3 === 0 ? 0.5 : 0),
    iban,
    blocked,
    changed: `${pad(changed.getUTCDate())}.${pad(changed.getUTCMonth() + 1)}.${changed.getUTCFullYear()}`,
  };
});

// 3500.5 -> "3.500,50"
function amount(value) {
  const [whole, cents] = value.toFixed(2).split('.');
  return whole.replace(/\B(?=(\d{3})+$)/g, '.') + ',' + cents;
}

const german = new Intl.Collator('de', { sensitivity: 'accent' });
const byName = (a, b) => german.compare(a.name, b.name) || a.id - b.id;

module.exports = { suppliers, subcategories, amount, byName };
