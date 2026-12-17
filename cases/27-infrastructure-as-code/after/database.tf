# What the DBA typed into psql over four years. On the old server it exists only inside the volume.

resource "postgresql_role" "app" {
  name                = "shop_app"
  login               = true
  password_wo         = trimspace(file("${var.secrets_dir}/shop_app"))
  password_wo_version = "1" # raise it to make Terraform set a new password from the file

  depends_on = [docker_container.db]
}

resource "postgresql_role" "report" {
  name                = "shop_report"
  login               = true
  password_wo         = trimspace(file("${var.secrets_dir}/shop_report"))
  password_wo_version = "1"
  statement_timeout   = 30000 # 2024-11: a report ran for forty minutes and held a lock

  depends_on = [docker_container.db]
}

resource "postgresql_database" "shop" {
  name  = "shop"
  owner = postgresql_role.app.name
}

# 2023-06: release 1.3 searches with similarity(). Only a superuser can create the extension,
# so it cannot travel with the application.
resource "postgresql_extension" "pg_trgm" {
  name     = "pg_trgm"
  database = postgresql_database.shop.name
}

# 2024-02, audit: reporting reads, nothing else. The wiki still says GRANT ALL.
resource "postgresql_grant" "report_reads" {
  database    = postgresql_database.shop.name
  role        = postgresql_role.report.name
  schema      = "public"
  object_type = "table"
  privileges  = ["SELECT"]
}

# The tables are created later, by the application. Without this, a table added by the next
# release is invisible to reporting, and a grant written before the first start grants nothing.
resource "postgresql_default_privileges" "report_reads_new_tables" {
  database    = postgresql_database.shop.name
  role        = postgresql_role.report.name
  owner       = postgresql_role.app.name
  schema      = "public"
  object_type = "table"
  privileges  = ["SELECT"]
}
