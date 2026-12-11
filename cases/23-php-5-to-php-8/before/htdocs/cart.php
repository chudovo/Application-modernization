<?php
class Cart
{
    var $lines;
    var $shipping;
    var $free_from;

    function Cart()
    {
        $this->lines = array();
        $this->shipping = 4.90;      // flat rate
        $this->free_from = 100;      // net value from which shipping is free
    }

    function add($product, $qty)
    {
        $net = $qty * $product['price'];
        if ($net == 0) return;       // a row of the form that was left empty
        $this->lines[] = array(
            'product_id' => $product['id'],
            'qty' => $qty,
            'price' => $product['price'],
            'vat_percent' => $product['vat_percent'],
            'net' => $net,
        );
    }

    function totals($discount)
    {
        $net = 0;
        $gross = 0;
        reset($this->lines);
        while (list(, $line) = each($this->lines)) {
            $line_net = round($line['net'] * (100 - $discount) / 100, 2);
            $line_gross = round($line_net * (1 + $line['vat_percent'] / 100), 2);
            $net += $line_net;
            $gross += $line_gross;
        }
        $shipping = $net >= $this->free_from ? 0 : $this->shipping;
        return array(
            'net' => $net,
            'vat' => $gross - $net,
            'shipping' => $shipping,
            'total' => $gross + $shipping,
        );
    }
}
