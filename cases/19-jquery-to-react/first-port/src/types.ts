export interface Order {
  id: number;
  customer: string;
  express: boolean;
  note: string;
  total: number;
}

export interface Line {
  sku: string;
  qty: string;
  price: string;
}
