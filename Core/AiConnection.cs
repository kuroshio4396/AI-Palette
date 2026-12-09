using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Palette {
    internal sealed class Provider {
        internal readonly string Name, BaseUrl;
        Provider(string name,string url){Name=name;BaseUrl=url;}
        public override string ToString(){return Name;}
        internal static readonly Provider[] All={
            new Provider("DeepSeek","https://api.deepseek.com"),
            new Provider("硅基流动","https://api.siliconflow.cn/v1"),
            new Provider("通义千问（北京）","https://dashscope.aliyuncs.com/compatible-mode/v1"),
            new Provider("Kimi Moonshot","https://api.moonshot.cn/v1"),
            new Provider("OpenAI 官方","https://api.openai.com/v1"),
            new Provider("Google Gemini","https://generativelanguage.googleapis.com/v1beta/openai"),
            new Provider("自定义","")
        };
    }

    internal sealed class AiProfile {
        public string BaseUrl {get;set;}
        public string Model {get;set;}
        public string Key {get;set;}

        internal Uri Endpoint(string resource) {
            Uri uri;
            if(!Uri.TryCreate((BaseUrl??"").Trim(),UriKind.Absolute,out uri) ||
               (uri.Scheme!="https" && !(uri.Scheme=="http" && uri.IsLoopback)) ||
               uri.UserInfo.Length!=0 || uri.Query.Length!=0 || uri.Fragment.Length!=0)
                throw new InvalidOperationException("请输入 HTTPS API 地址。本机服务也支持 http://localhost。");
            var path=uri.AbsoluteUri.TrimEnd('/');
            const string chat="/chat/completions";
            if(path.EndsWith(chat,StringComparison.OrdinalIgnoreCase))path=path.Substring(0,path.Length-chat.Length);
            else if(path.EndsWith("/models",StringComparison.OrdinalIgnoreCase))path=path.Substring(0,path.Length-"/models".Length);
            return new Uri(path+"/"+resource);
        }

        internal string Credential() {
            var key=(Key??"").Trim();
            if(key.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase))key=key.Substring(7).Trim();
            foreach(char ch in key)if(ch<=32 || ch>=127)
                throw new InvalidOperationException("API Key 含有空格、换行或非英文字符，请重新粘贴完整密钥。");
            return key;
        }

        internal void Validate(bool requireModel) {
            var uri=Endpoint("models");
            string token=Credential();
            if(!uri.IsLoopback && token.Length==0)
                throw new InvalidOperationException("请填写该服务的 API Key。");
            if(requireModel && string.IsNullOrWhiteSpace(Model))
                throw new InvalidOperationException("请填写或选择支持聊天的模型 ID。");
        }
    }

    internal sealed class AiSettings {
        public string Active {get;set;}
        public Dictionary<string,AiProfile> Profiles {get;set;}
        public AiSettings(){Active=Provider.All[0].Name;Profiles=new Dictionary<string,AiProfile>();}
        internal AiProfile Get(Provider provider) {
            AiProfile p;
            return Profiles.TryGetValue(provider.Name,out p)?p:new AiProfile{BaseUrl=provider.BaseUrl,Key="",Model=""};
        }
        string revision;
        static string Fingerprint(byte[] bytes) {
            using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(bytes));
        }
        internal bool Ready(out AiProfile profile) {
            if(!Profiles.TryGetValue(Active,out profile) || profile==null)return false;
            try{profile.Validate(true);return true;}catch(InvalidOperationException){return false;}
        }
        internal static readonly string DefaultFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AI调色盘","api-settings.bin");
        internal static AiSettings Load(string path) {
            if(!File.Exists(path))return new AiSettings();
            byte[] encrypted=File.ReadAllBytes(path);
            byte[] bytes=ProtectedData.Unprotect(encrypted,null,DataProtectionScope.CurrentUser);
            var settings=new JavaScriptSerializer().Deserialize<AiSettings>(Encoding.UTF8.GetString(bytes));
            if(settings==null || settings.Profiles==null)throw new InvalidDataException("API 设置损坏。");
            settings.revision=Fingerprint(encrypted);
            return settings;
        }
        static void WithLock(string path,Action action) {
            var key=Fingerprint(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())).Replace('/','_');
            using(var mutex=new Mutex(false,"Local\\AIPaletteSettings-"+key)){
                bool held=false;
                try {
                    try{held=mutex.WaitOne(3000);}catch(AbandonedMutexException){held=true;}
                    if(!held)throw new IOException("设置正在由其他窗口更新。");
                    action();
                }finally{if(held)mutex.ReleaseMutex();}
            }
        }
        internal void Remember(string path,string active,Dictionary<string,AiProfile> profiles) {
            WithLock(path,delegate{
                string current=File.Exists(path)?Fingerprint(File.ReadAllBytes(path)):null;
                if(current!=revision)throw new InvalidOperationException("本机记忆已更改，请取消并重新打开设置。");
                var next=new AiSettings{Active=active,Profiles=new Dictionary<string,AiProfile>(profiles)};
                next.Write(path);
                Active=active;Profiles=next.Profiles;revision=next.revision;
            });
        }
        internal void Forget(string path) {
            WithLock(path,delegate{
                string directory=Path.GetDirectoryName(path);
                string prefix=Path.GetFileName(path)+".";
                if(Directory.Exists(directory)){
                    foreach(string temp in Directory.GetFiles(directory,prefix+"*.tmp")){
                        var name=Path.GetFileNameWithoutExtension(temp).Substring(prefix.Length);
                        Guid id;
                        if(Guid.TryParseExact(name,"N",out id))File.Delete(temp);
                    }
                    File.Delete(path);
                }
                Profiles.Clear();Active=Provider.All[0].Name;revision=null;
            });
        }
        void Write(string path) {
            var json=new JavaScriptSerializer().Serialize(this);
            var data=ProtectedData.Protect(Encoding.UTF8.GetBytes(json),null,DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllBytes(temp,data);
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
                revision=Fingerprint(data);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }
}
