package contract;

import java.io.ByteArrayOutputStream;
import java.net.CookieManager;
import java.net.URI;
import java.net.URLEncoder;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Base64;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

import org.jsoup.Jsoup;
import org.jsoup.nodes.Document;
import org.jsoup.nodes.Element;

/**
 * What a browser does and nothing more: it keeps cookies, follows redirects and links, and sends a form with
 * every field the page put into it, hidden ones included. It knows nothing about either implementation.
 */
final class Browser {

    static final String BASE = System.getenv().getOrDefault("EXPENSES_URL", "http://localhost:18080/expenses");

    private final String user;
    private final String language;
    private CookieManager cookies = new CookieManager();
    private HttpClient http = client();

    Browser(String user) {
        this(user, "de-DE");
    }

    Browser(String user, String language) {
        this.user = user;
        this.language = language;
    }

    /** The session cookie is gone, as after a timeout or a restart of the browser. */
    void forgetSession() {
        cookies = new CookieManager();
        http = client();
    }

    private HttpClient client() {
        return HttpClient.newBuilder().cookieHandler(cookies).followRedirects(HttpClient.Redirect.NORMAL).build();
    }

    Page get(String path) {
        return send(request(path.startsWith("http") ? path : BASE + path).GET());
    }

    /** A request the pages never offer: a POST written by hand, with the hidden fields of a form the user does have. */
    Page forge(String path, Page hiddenFieldsFrom, Map<String, String> fields) {
        Map<String, String> all = new LinkedHashMap<>();
        for (Element hidden : hiddenFieldsFrom.html().select("form input[type=hidden]")) {
            if (!hidden.attr("name").equals("page")) {
                all.put(hidden.attr("name"), hidden.attr("value"));
            }
        }
        all.putAll(fields);
        return send(request(BASE + path).header("Content-Type", "application/x-www-form-urlencoded")
                .POST(HttpRequest.BodyPublishers.ofString(urlEncoded(all))));
    }

    private HttpRequest.Builder request(String url) {
        HttpRequest.Builder request = HttpRequest.newBuilder(URI.create(url))
                .header("Accept", "text/html,*/*").header("Accept-Language", language);
        if (user != null) {
            request.header("Authorization",
                    "Basic " + Base64.getEncoder().encodeToString(user.getBytes(StandardCharsets.UTF_8)));
        }
        return request;
    }

    private Page send(HttpRequest.Builder request) {
        try {
            HttpResponse<byte[]> response = http.send(request.build(), HttpResponse.BodyHandlers.ofByteArray());
            return new Page(response);
        } catch (Exception e) {
            throw new AssertionError("No answer from " + BASE, e);
        }
    }

    private static String urlEncoded(Map<String, String> fields) {
        StringBuilder body = new StringBuilder();
        fields.forEach((name, value) -> body.append(body.length() == 0 ? "" : "&")
                .append(URLEncoder.encode(name, StandardCharsets.UTF_8)).append('=')
                .append(URLEncoder.encode(value, StandardCharsets.UTF_8)));
        return body.toString();
    }

    final class Page {

        private final HttpResponse<byte[]> response;
        private Document html;

        Page(HttpResponse<byte[]> response) {
            this.response = response;
        }

        int status() {
            return response.statusCode();
        }

        byte[] bytes() {
            return response.body();
        }

        String header(String name) {
            return response.headers().firstValue(name).orElse("");
        }

        Document html() {
            if (html == null) {
                html = Jsoup.parse(new String(response.body(), StandardCharsets.UTF_8), response.uri().toString());
            }
            return html;
        }

        String heading() {
            return html().select("h1").text();
        }

        /** The text of the element with this id, as the user reads it. */
        String field(String id) {
            Element element = html().getElementById(id);
            if (element == null) {
                throw new AssertionError("No element #" + id + " on the page \"" + heading() + "\" (" + status() + ")");
            }
            return element.text();
        }

        List<String> texts(String css) {
            return html().select(css).eachText();
        }

        List<String> errors() {
            return texts(".errors li");
        }

        Page click(String linkText) {
            for (Element link : html().select("a[href]")) {
                if (link.text().equals(linkText)) {
                    return get(link.absUrl("href"));
                }
            }
            throw new AssertionError("No link \"" + linkText + "\" on the page \"" + heading() + "\" (" + status() + ")");
        }

        boolean hasButton(String label) {
            return !html().select("input[type=submit][value=" + label + "]").isEmpty();
        }

        /** The form that has a button with this label. */
        Form form(String buttonLabel) {
            for (Element form : html().select("form")) {
                if (!form.select("input[type=submit][value=" + buttonLabel + "]").isEmpty()) {
                    return new Form(form);
                }
            }
            throw new AssertionError("No form with a button \"" + buttonLabel + "\" on the page \"" + heading()
                    + "\" (" + status() + "): " + html().text());
        }
    }

    final class Form {

        private record Upload(String fileName, String type, byte[] bytes) {
        }

        private final Element form;
        private final Map<String, String> typed = new LinkedHashMap<>();
        private final Map<String, Boolean> ticked = new LinkedHashMap<>();
        private final Map<String, Upload> files = new LinkedHashMap<>();

        Form(Element form) {
            this.form = form;
        }

        /** What the field shows before the user types. */
        String value(String name) {
            return input(name).attr("value");
        }

        boolean isTicked(String name) {
            return form.select("input[type=checkbox][name=" + name + "]").first().hasAttr("checked");
        }

        Form type(String name, String value) {
            input(name);
            typed.put(name, value);
            return this;
        }

        Form tick(String name, boolean on) {
            ticked.put(name, on);
            return this;
        }

        Form choose(String name, String fileName, String type, byte[] bytes) {
            files.put(name, new Upload(fileName, type, bytes));
            return this;
        }

        private Element input(String name) {
            Element input = form.select("input[name=" + name + "]").first();
            if (input == null) {
                throw new AssertionError("No field \"" + name + "\" in the form: " + form.outerHtml());
            }
            return input;
        }

        /** Sends the form the way a browser does when the user presses the button with this label. */
        Page submit(String buttonLabel) {
            List<String[]> fields = new ArrayList<>();
            List<Object[]> uploads = new ArrayList<>();
            for (Element input : form.select("input")) {
                String name = input.attr("name");
                String type = input.attr("type").toLowerCase();
                if (type.equals("submit")) {
                    if (input.attr("value").equals(buttonLabel) && !name.isEmpty()) {
                        fields.add(new String[] {name, input.attr("value")});
                    }
                } else if (name.isEmpty()) {
                    continue;
                } else if (type.equals("checkbox")) {
                    if (ticked.getOrDefault(name, input.hasAttr("checked"))) {
                        fields.add(new String[] {name, input.hasAttr("value") ? input.attr("value") : "on"});
                    }
                } else if (type.equals("file")) {
                    Upload upload = files.getOrDefault(name, new Upload("", "application/octet-stream", new byte[0]));
                    uploads.add(new Object[] {name, upload});
                } else {
                    fields.add(new String[] {name, typed.getOrDefault(name, input.attr("value"))});
                }
            }
            HttpRequest.Builder request = request(form.absUrl("action"));
            if (form.attr("enctype").equalsIgnoreCase("multipart/form-data")) {
                String boundary = "----contract" + System.nanoTime();
                ByteArrayOutputStream body = new ByteArrayOutputStream();
                for (String[] field : fields) {
                    write(body, "--" + boundary + "\r\nContent-Disposition: form-data; name=\"" + field[0] + "\"\r\n\r\n"
                            + field[1] + "\r\n");
                }
                for (Object[] entry : uploads) {
                    Upload upload = (Upload) entry[1];
                    write(body, "--" + boundary + "\r\nContent-Disposition: form-data; name=\"" + entry[0]
                            + "\"; filename=\"" + upload.fileName() + "\"\r\nContent-Type: " + upload.type() + "\r\n\r\n");
                    body.writeBytes(upload.bytes());
                    write(body, "\r\n");
                }
                write(body, "--" + boundary + "--\r\n");
                request.header("Content-Type", "multipart/form-data; boundary=" + boundary)
                        .POST(HttpRequest.BodyPublishers.ofByteArray(body.toByteArray()));
            } else {
                Map<String, String> all = new LinkedHashMap<>();
                fields.forEach(field -> all.put(field[0], field[1]));
                request.header("Content-Type", "application/x-www-form-urlencoded")
                        .POST(HttpRequest.BodyPublishers.ofString(urlEncoded(all)));
            }
            return send(request);
        }

        private static void write(ByteArrayOutputStream body, String text) {
            body.writeBytes(text.getBytes(StandardCharsets.UTF_8));
        }
    }
}
