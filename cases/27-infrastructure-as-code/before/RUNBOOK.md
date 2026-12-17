# Shop server: how to set it up

*Wiki page, last edited in 2021. This is the only written description of the server.*

1. Create the network and the volume for the database.

       docker network create shop
       docker volume create shop-pgdata

2. Start PostgreSQL. The superuser password is in the password manager under "shop-db".

       docker run -d --name shop-db --network shop -p 5432:5432 \
         -v shop-pgdata:/var/lib/postgresql/data -e POSTGRES_PASSWORD=... postgres:17

3. Create the roles and the database.

       CREATE ROLE shop_app LOGIN PASSWORD '...';
       CREATE ROLE shop_report LOGIN PASSWORD '...';
       CREATE DATABASE shop OWNER shop_app;

4. Start the application. It creates its tables on the first start.

       docker run -d --name shop-app --network shop \
         -e DB_HOST=shop-db -e DB_PASSWORD=... shop-orders:<version>

5. Reporting needs access to the tables.

       GRANT ALL ON ALL TABLES IN SCHEMA public TO shop_report;

6. Copy `nginx.conf` from this page to `/srv/shop/nginx.conf` and start the proxy.

       docker run -d --name shop-proxy --network shop -p 80:80 \
         -v /srv/shop/nginx.conf:/etc/nginx/conf.d/default.conf:ro nginx:1.29

`nginx.conf`:

    server {
        listen 80;
        location / {
            proxy_pass http://shop-app:8080;
            proxy_set_header Host $host;
            proxy_set_header X-Forwarded-For $remote_addr;
        }
    }
