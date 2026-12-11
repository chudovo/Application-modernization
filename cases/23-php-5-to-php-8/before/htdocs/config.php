<?php
// Shop back office. Included at the top of every page.
error_reporting(E_ALL & ~E_NOTICE & ~E_DEPRECATED);

$db_host = getenv('DB_HOST');
$db_user = getenv('DB_USER');
$db_pass = getenv('DB_PASSWORD');
$db_name = getenv('DB_NAME');
$api_key = getenv('API_KEY');

$link = mysql_connect($db_host, $db_user, $db_pass) or die('Database is not available');
mysql_select_db($db_name, $link) or die('Database is not available');

// Left from the server before this one, where magic quotes were on.
if (get_magic_quotes_gpc()) {
    while (list($key, $value) = each($_POST)) {
        if (!is_array($value)) $_POST[$key] = stripslashes($value);
    }
}

session_start();

require_once dirname(__FILE__) . '/functions.php';
