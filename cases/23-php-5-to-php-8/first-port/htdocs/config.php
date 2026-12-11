<?php
// Shop back office. Included at the top of every page.
// First port to PHP 8: every call that no longer exists is replaced by its nearest equivalent. Nothing else is touched.
error_reporting(E_ALL & ~E_NOTICE & ~E_DEPRECATED);

$db_host = getenv('DB_HOST');
$db_user = getenv('DB_USER');
$db_pass = getenv('DB_PASSWORD');
$db_name = getenv('DB_NAME');
$api_key = getenv('API_KEY');

$link = mysqli_connect($db_host, $db_user, $db_pass, $db_name) or die('Database is not available');
mysqli_set_charset($link, 'utf8mb4');      // as every migration guide says

// get_magic_quotes_gpc() is gone and so is the block that used it.

session_start();

require_once dirname(__FILE__) . '/functions.php';
