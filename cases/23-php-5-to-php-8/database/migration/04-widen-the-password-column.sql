-- md5() gives 32 characters; password_hash() gives 60 today and may give more with a later algorithm.
-- After this script the application may be started with UPGRADE_PASSWORDS=1.
-- From the first sign-in on, the old application can no longer check that user: there is no way back after this point.
ALTER TABLE users MODIFY password VARCHAR(255) CHARACTER SET ascii COLLATE ascii_bin NOT NULL;
