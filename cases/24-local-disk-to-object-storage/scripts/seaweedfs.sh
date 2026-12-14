#!/usr/bin/env bash
# An S3-compatible object store on localhost:8333 with a bucket named "attachments". Any access key is accepted.
set -euo pipefail
docker run -d --name seaweedfs -p 8333:8333 chrislusf/seaweedfs:4.57 server -s3 -ip.bind=0.0.0.0 > /dev/null
for _ in $(seq 1 60); do curl -s -o /dev/null http://localhost:8333 && break; sleep 1; done
curl -s -o /dev/null -w "bucket created: %{http_code}\n" -X PUT http://localhost:8333/attachments
docker exec seaweedfs weed version | head -1
