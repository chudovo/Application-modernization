<?php
declare(strict_types=1);

namespace Shop;

final class Page
{
    public static function h(string|int|null $text): string
    {
        // The flags are spelled out: the default changed in PHP 8.1 and may change again.
        return htmlspecialchars((string) $text, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
    }

    public static function header(string $title): void
    {
        header('Content-Type: text/html; charset=utf-8');
        echo '<!DOCTYPE html><html><head><meta charset="utf-8"><title>' . self::h($title) . '</title></head><body>';
        if (Auth::isSignedIn()) {
            echo '<p class="nav">Signed in as ' . self::h($_SESSION['login'])
               . ' | <a href="customers.php">Customers</a> | <a href="order_new.php">New order</a>'
               . ' | <a href="report.php">Report</a> | <a href="logout.php">Sign out</a></p>';
        }
        echo '<h1>' . self::h($title) . '</h1>';
    }

    public static function footer(): void
    {
        echo '</body></html>';
    }

    /** @param list<string> $errors */
    public static function errors(array $errors): void
    {
        if ($errors === []) return;
        echo '<ul class="errors">';
        foreach ($errors as $error) echo '<li>' . self::h($error) . '</li>';
        echo '</ul>';
    }

    public static function notFound(string $title, string $message): never
    {
        self::header($title);
        echo '<p class="errors">' . self::h($message) . '</p>';
        self::footer();
        exit;
    }

    /** A field of the request as text. An array where text is expected counts as not sent. */
    public static function field(array $source, string $name): string
    {
        $value = $source[$name] ?? '';
        return is_string($value) ? trim($value) : '';
    }

    /** @return list<string> */
    public static function listField(array $source, string $name): array
    {
        $value = $source[$name] ?? [];
        return is_array($value) ? array_values(array_filter($value, 'is_string')) : [];
    }
}
