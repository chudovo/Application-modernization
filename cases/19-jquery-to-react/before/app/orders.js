// The order entry screen as such screens were written with jQuery: the page is the state,
// handlers read it and write it, and the requests are one-liners.
$(function () {
  var pending = null;

  function escapeHtml(text) { return $('<div>').text(text).html(); }
  function parseNumber(text) { return parseFloat(String(text).replace(',', '.')) || 0; }
  function formatMoney(value) {
    var parts = value.toFixed(2).split('.');
    return parts[0].replace(/\B(?=(\d{3})+(?!\d))/g, '.') + ',' + parts[1] + ' €';
  }

  // ---- the list ----
  function render(orders) {
    var html = '';
    $.each(orders, function (i, order) {
      html += '<tr data-test="row" data-id="' + order.id + '">' +
        '<td data-test="customer">' + escapeHtml(order.customer) + '</td>' +
        '<td data-test="order-total">' + formatMoney(order.total) + '</td>' +
        '<td data-test="order-express">' + (order.express ? 'express' : '') + '</td>' +
        '<td data-test="order-note">' + escapeHtml(order.note).replace(/\n/g, '<br>') + '</td>' +
        '<td><button type="button" class="delete" data-test="delete">Delete</button></td>' +
        '</tr>';
    });
    $('#orders').html(html);
  }

  function loadOrders() {
    if (pending) pending.abort();
    pending = $.getJSON('api/orders', { q: $('#search').val() }).done(render);
  }

  $('#search').on('input', loadOrders);

  $('#orders').on('click', '.delete', function () {
    var id = $(this).closest('tr').data('id');
    if (!confirm('Delete order ' + id + '?')) return;
    $.ajax({ url: 'api/orders/' + id, type: 'DELETE' }).done(function () {
      $('#message').text('Order ' + id + ' deleted');
      loadOrders();
    });
  });

  // ---- the form ----
  function addLine() {
    var $line = $('<tr data-test="line">' +
      '<td><input class="sku" data-test="sku" size="10"></td>' +
      '<td><input class="qty" data-test="qty" size="6"></td>' +
      '<td><input class="price" data-test="price" size="8"></td>' +
      '<td class="line-total" data-test="line-total"></td>' +
      '<td><button type="button" class="remove" data-test="remove-line">Remove</button></td>' +
      '</tr>').appendTo('#lines');
    recalculate();
    return $line;
  }

  function recalculate() {
    var total = 0;
    $('#lines tr').each(function () {
      var amount = parseNumber($(this).find('.qty').val()) * parseNumber($(this).find('.price').val());
      $(this).find('.line-total').text(formatMoney(amount));
      total += amount;
    });
    $('#total').text(formatMoney(total));
  }

  $('#add-line').on('click', function () { addLine().find('.sku').focus(); });
  $('#lines').on('click', '.remove', function () { $(this).closest('tr').remove(); recalculate(); });
  $('#lines').on('input', 'input', recalculate);

  $('#order-form').on('submit', function (event) {
    event.preventDefault();
    var $save = $('#save').prop('disabled', true);
    $('.error').text('');
    $('#message').text('');

    $.post('api/orders', {
      customer: $('#customer').val(),
      express: $('#express').is(':checked') ? 1 : 0,
      note: $('#note').val(),
      lines: $('#lines tr').map(function () {
        return { sku: $(this).find('.sku').val(), qty: parseNumber($(this).find('.qty').val()), price: parseNumber($(this).find('.price').val()) };
      }).get()
    }).done(function () {
      $('#order-form')[0].reset();
      $('#lines').empty();
      addLine();
      $('#message').text('Saved');
      loadOrders();
    }).fail(function (xhr) {
      if (xhr.status !== 422) return;
      $.each(xhr.responseJSON.errors, function (field, text) { $('#error-' + field).text(text); });
    }).always(function () {
      $save.prop('disabled', false);
    });
  });

  addLine();
  loadOrders();
});
