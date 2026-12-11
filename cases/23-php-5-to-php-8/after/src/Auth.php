<?php
declare(strict_types=1);

namespace Shop;

final class Auth
{
    public static function signIn(string $login, string $password): bool
    {
        $user = Database::one('SELECT id, login, password FROM users WHERE login = ?', [$login]);
        if ($user === null) return false;

        $stored = (string) $user['password'];
        $isMd5 = (bool) preg_match('/^[0-9a-f]{32}$/i', $stored);
        $matches = $isMd5 ? hash_equals(strtolower($stored), md5($password)) : password_verify($password, $stored);
        if (!$matches) return false;

        // Only this moment has the password in clear text, so only here can the md5 be replaced.
        // Switched on after database/migration/04: a CHAR(32) column cannot hold the new hash,
        // and the old application cannot check it.
        if (getenv('UPGRADE_PASSWORDS') === '1' && ($isMd5 || password_needs_rehash($stored, PASSWORD_DEFAULT))) {
            Database::connection()
                ->prepare('UPDATE users SET password = ? WHERE id = ?')
                ->execute([password_hash($password, PASSWORD_DEFAULT), $user['id']]);
        }

        session_regenerate_id(true);       // the visitor's old session number is not carried into the signed-in session
        $_SESSION['user_id'] = (int) $user['id'];
        $_SESSION['login'] = (string) $user['login'];
        return true;
    }

    public static function isSignedIn(): bool
    {
        return isset($_SESSION['user_id']);
    }

    public static function requireLogin(): void
    {
        if (!self::isSignedIn()) {
            header('Location: login.php');
            exit;
        }
    }

    public static function signOut(): void
    {
        $_SESSION = [];
        session_destroy();
        setcookie(session_name(), '', ['expires' => 1, 'path' => '/']);
    }
}
