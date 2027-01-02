
namespace HomeDB.Domain.Common
{
    public class AuditLogActions
    {
        public const string Login = "LOGIN";
        public const string Register = "REGISTER";
        public const string Logout = "LOGOUT";
        public const string ChangePassword = "CHANGE_PASSWORD";
        public const string UploadFile = "UPLOAD_FILE";
        public const string DownloadFile = "DOWNLOAD_FILE";
        public const string DeleteFile = "DELETE_FILE";
        public const string CreateFolder = "CREATE_FOLDER";
        public const string ChangeFolderName = "CHANGE_FOLDER_NAME";
        public const string ChangeParentFolder = "CHANGE_PARENT_FOLDER";
        public const string DeleteFolder = "DELETE_FOLDER";
        public const string DeleteUser = "DELETE_USER";
        public const string UpdateProfile = "UPDATE_PROFILE";
        public const string AddTorrent = "ADD_TORRENT";
        public const string CancelTorrent = "CANCEL_TORRENT";
        public const string DeleteTorrent = "DELETE_TORRENT";
        public const string OrganizeMedia = "ORGANIZE_MEDIA";
        public const string DeleteTorrentFiles = "DELETE_TORRENT_FILES";
    }
}