<?php
declare(strict_types=1);
require __DIR__ . '/../src/bootstrap.php';

Shop\Auth::signOut();
header('Location: login.php');
