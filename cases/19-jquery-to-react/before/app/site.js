// Loaded on every page of the old application, years before this screen was written.
// Nothing in orders.js mentions any of it, and every request that orders.js makes goes through it.
$(function () {
  // Every request carries the CSRF token that the server rendered into the page.
  $.ajaxSetup({ headers: { 'X-CSRF-Token': $('meta[name="csrf-token"]').attr('content') } });

  // "Working…" while any request is running.
  $(document).ajaxStart(function () { $('#busy').show(); });
  $(document).ajaxStop(function () { $('#busy').hide(); });

  // The session ran out: the server answers 401 to a request made by script.
  $(document).ajaxError(function (event, xhr) {
    if (xhr.status === 401) $('#session-expired').show();
  });
});
