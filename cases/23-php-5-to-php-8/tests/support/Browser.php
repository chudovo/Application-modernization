<?php
declare(strict_types=1);

final class Response
{
    public function __construct(public int $status, public array $headers, public string $body) {}

    public function header(string $name): ?string
    {
        return $this->headers[strtolower($name)][0] ?? null;
    }

    /** Text of the element with this id, as a user reads it. */
    public function text(string $id): ?string
    {
        $nodes = $this->xpath("//*[@id='$id']");
        return $nodes ? trim(preg_replace('/\s+/', ' ', $nodes[0])) : null;
    }

    /** @return string[] text of every node the expression finds */
    public function xpath(string $expression): array
    {
        if ($this->body === '') return [];
        $document = new DOMDocument();
        @$document->loadHTML('<?xml encoding="utf-8"?>' . $this->body);
        $out = [];
        foreach ((new DOMXPath($document))->query($expression) as $node) $out[] = $node->textContent;
        return $out;
    }

    /** @return string[] */
    public function errors(): array
    {
        return $this->xpath("//*[contains(@class, 'errors')]//li | //p[contains(@class, 'errors')]");
    }
}

/** A browser as far as the scenarios need one: cookies are kept, redirects are not followed. */
final class Browser
{
    private array $cookies = [];

    public function __construct(private string $baseUrl) {}

    public function get(string $path): Response { return $this->request('GET', $path, null); }

    public function post(string $path, array $fields): Response { return $this->request('POST', $path, http_build_query($fields)); }

    public function cookie(string $name): ?string { return $this->cookies[$name] ?? null; }

    public function setCookie(string $name, string $value): void { $this->cookies[$name] = $value; }

    public function signIn(string $login = 'admin', string $password = 'werkstatt'): Response
    {
        return $this->post('/login.php', ['login' => $login, 'password' => $password]);
    }

    private function request(string $method, string $path, ?string $body): Response
    {
        $headers = [];
        $curl = curl_init($this->baseUrl . $path);
        curl_setopt_array($curl, [
            CURLOPT_RETURNTRANSFER => true,
            CURLOPT_CUSTOMREQUEST => $method,
            CURLOPT_TIMEOUT => 20,
            CURLOPT_HEADERFUNCTION => static function ($curl, string $line) use (&$headers): int {
                if (str_contains($line, ':')) {
                    [$name, $value] = explode(':', $line, 2);
                    $headers[strtolower(trim($name))][] = trim($value);
                }
                return strlen($line);
            },
        ]);
        if ($body !== null) curl_setopt($curl, CURLOPT_POSTFIELDS, $body);
        if ($this->cookies) {
            $pairs = [];
            foreach ($this->cookies as $name => $value) $pairs[] = "$name=$value";
            curl_setopt($curl, CURLOPT_COOKIE, implode('; ', $pairs));
        }
        $text = curl_exec($curl);
        if ($text === false) throw new RuntimeException("$method $path: " . curl_error($curl));
        $status = curl_getinfo($curl, CURLINFO_RESPONSE_CODE);
        foreach ($headers['set-cookie'] ?? [] as $cookie) {
            [$pair] = explode(';', $cookie);
            [$name, $value] = explode('=', $pair, 2);
            if ($value === 'deleted') unset($this->cookies[$name]); else $this->cookies[$name] = $value;
        }
        return new Response($status, $headers, $text);
    }
}
