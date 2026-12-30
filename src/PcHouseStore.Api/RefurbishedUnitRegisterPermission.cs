namespace PcHouseStore.Api;

public static class RefurbishedUnitRegisterPermission
{
    public static bool IsAllowedProfile(string profile) =>
        profile is "EMPLOYEE" or "MANAGER" or "ADMIN";
}
