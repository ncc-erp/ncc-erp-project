using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Abp.Application.Services;
using Abp.IdentityFramework;
using Abp.Runtime.Session;
using ProjectManagement.Authorization.Users;
using ProjectManagement.MultiTenancy;
using Abp.Dependency;
using Abp.ObjectMapping;
using NccCore.IoC;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using ProjectManagement.Configuration;
using ProjectManagement.Utils;
using Abp.UI;
using Microsoft.AspNetCore.Http;

namespace ProjectManagement
{
    /// <summary>
    /// Derive your application services from this class.
    /// </summary>
    public abstract class ProjectManagementAppServiceBase : ApplicationService
    {
        public TenantManager TenantManager { get; set; }

        public UserManager UserManager { get; set; }
        protected IWorkScope WorkScope { get; set; }
        public IHttpContextAccessor HttpContextAccessor { get; }
        protected ProjectManagementAppServiceBase()
        {
            LocalizationSourceName = ProjectManagementConsts.LocalizationSourceName;
            WorkScope = IocManager.Instance.Resolve<IWorkScope>();
            ObjectMapper = IocManager.Instance.Resolve<IObjectMapper>();
            UserManager = IocManager.Instance.Resolve<UserManager>();
            TenantManager = IocManager.Instance.Resolve<TenantManager>();
            HttpContextAccessor = IocManager.Instance.Resolve<IHttpContextAccessor>();

        }

        protected virtual async Task<User> GetCurrentUserAsync()
        {
            var user = await UserManager.FindByIdAsync(AbpSession.GetUserId().ToString());
            if (user == null)
            {
                throw new Exception("There is no current user!");
            }

            return user;
        }

        protected virtual Task<Tenant> GetCurrentTenantAsync()
        {
            return TenantManager.GetByIdAsync(AbpSession.GetTenantId());
        }

        protected virtual void CheckErrors(IdentityResult identityResult)
        {
            identityResult.CheckErrors(LocalizationManager);
        }

        protected virtual async Task<User> GetUserByEmailAsync(string emailAddress)
        {
           return await WorkScope.GetAll<User>()
                .Where(x => x.EmailAddress.ToLower().Trim() == emailAddress.ToLower().Trim())
                .FirstOrDefaultAsync();
        }
        protected virtual long GetUserIdByEmail(string emailAddress)
        {
            return WorkScope.GetAll<User>()
                 .Where(x => x.EmailAddress.ToLower().Trim() == emailAddress.ToLower().Trim())
                 .Select(x => x.Id)
                 .FirstOrDefault();
        }

        protected  List<User> GetUsers(List<string> emails)
        {
            return WorkScope.GetAll<User>()
                 .Where(x => emails.Contains(x.EmailAddress))
                 .ToList();
        }
        /// <summary>
        /// True when the request carries the X-Secret-Key header matching the configured security code.
        /// Used by server-to-server endpoints (Timesheet, HRM, Mezon bot...) that are called without a user login.
        /// </summary>
        protected bool IsValidSecurityCode()
        {
            var secretCode = SettingManager.GetSettingValue(AppSettingNames.SecurityCode);
            var securityCodeHeader = HttpContextAccessor.HttpContext?.Request.Headers["X-Secret-Key"].ToString();
            return HashingUtils.SecretEquals(secretCode, securityCodeHeader);
        }

        protected void CheckSecurityCode()
        {
            if (IsValidSecurityCode())
                return;

            // Never echo any part of the configured secret or the received header back to the caller.
            throw new UserFriendlyException("SecretCode does not match!");
        }
    }
}
