-- Optional: run the API under a least-privilege SQL principal instead of your Windows admin identity.
-- Run as an administrator against the CarInADay database AFTER `dotnet ef database update`.
-- Replace the Windows account placeholder; no password is stored here (Windows authentication).
-- Migrations keep running under your own account; the app account cannot change schema.

USE [CarInADay];
GO
CREATE USER [car_app] FOR LOGIN [MACHINE\car-app-account];   -- placeholder: a Windows login you create
GO
ALTER ROLE db_datareader ADD MEMBER [car_app];
ALTER ROLE db_datawriter ADD MEMBER [car_app];
GRANT UPDATE ON SEQUENCE::dbo.CarNumberSequence TO [car_app];   -- NEXT VALUE FOR
GO
-- History is append-only: the trigger already blocks UPDATE/DELETE; deny them too (defence in depth).
DENY UPDATE, DELETE ON dbo.CarHistory TO [car_app];
-- CARs and attachments are never physically deleted by the app.
DENY DELETE ON dbo.Cars TO [car_app];
DENY DELETE ON dbo.Attachments TO [car_app];
GO
