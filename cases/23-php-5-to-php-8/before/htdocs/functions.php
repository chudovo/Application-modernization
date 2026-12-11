<?php
function h($text) {
    return htmlspecialchars($text);
}

function q($value) {
    return "'" . mysql_real_escape_string($value) . "'";
}

function money($amount) {
    return number_format($amount, 2, ',', '.');
}

function valid_email($email) {
    return eregi('^[a-z0-9._-]+@[a-z0-9.-]+\.[a-z]{2,}$', $email);
}

function require_login() {
    if (!isset($_SESSION['user_id'])) {
        header('Location: login.php');
        exit;
    }
}

function page_header($title) {
    header('Content-Type: text/html; charset=utf-8');
    echo '<!DOCTYPE html><html><head><meta charset="utf-8"><title>' . h($title) . '</title></head><body>';
    if (isset($_SESSION['user_id'])) {
        echo '<p class="nav">Signed in as ' . h($_SESSION['login'])
           . ' | <a href="customers.php">Customers</a> | <a href="order_new.php">New order</a>'
           . ' | <a href="report.php">Report</a> | <a href="logout.php">Sign out</a></p>';
    }
    echo '<h1>' . h($title) . '</h1>';
}

function page_footer() {
    echo '</body></html>';
}

function show_errors($errors) {
    if (count($errors) == 0) return;
    echo '<ul class="errors">';
    reset($errors);
    while (list(, $error) = each($errors)) {
        echo '<li>' . h($error) . '</li>';
    }
    echo '</ul>';
}
